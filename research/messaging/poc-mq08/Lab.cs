using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using System.Diagnostics;
using System.Text.Json;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

public sealed record Frame(Step Step, State State, int Receipts);
public sealed record Trace(string Name, Frame[] Frames, Receipt[] Journal, int SagaConflicts = 0);

public sealed class Lab(string pg, Uri rabbit, string schema, NpgsqlDataSource db, Fixtures fixtures) : IAsyncDisposable
{
    private readonly Participants _participants = new(db, fixtures);
    private readonly Holds _holds = new();
    private static readonly TimeSpan TimerDelay = TimeSpan.FromSeconds(2);
    private readonly string[] _queues = [schema + "_checkout", schema + "_stock", schema + "_billing"];
    private IHost? _host;
    private IMessageBus Bus => _host!.Services.GetRequiredService<IMessageBus>();

    private async Task Start()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(fixtures);
        builder.Services.AddSingleton(_participants);
        builder.Services.AddSingleton(_holds);
        builder.Services.AddResourceSetupOnStartup();
        builder.UseWolverine(o =>
        {
            o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
            o.Discovery.DisableConventionalDiscovery().IncludeType<CheckoutSaga>()
                .IncludeType<InventoryHandler>().IncludeType<BillingHandler>();
            o.PersistMessagesWithPostgresql(pg, schema);
            o.Durability.Mode = DurabilityMode.Solo;
            o.UseRabbitMq(rabbit).AutoProvision().DisableDeadLetterQueueing();
            // Two consumers can load the same saga. The later write fails its version check.
            // Without a retry policy Wolverine discards that reply and its effect is never handled.
            o.Policies.OnException<SagaConcurrencyException>().RetryWithCooldown(
                TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(250));
            o.ListenToRabbitQueue(_queues[0]).ProcessInline().PreFetchCount(1).ListenerCount(2);
            foreach (var q in _queues.Skip(1)) o.ListenToRabbitQueue(q).UseDurableInbox().PreFetchCount(1);
            o.PublishMessage<OpenCheckout>().ToRabbitQueue(_queues[0]).SendInline();
            o.PublishMessage<Reply>().ToRabbitQueue(_queues[0]).SendInline();
            o.PublishMessage<StockJob>().ToRabbitQueue(_queues[1]).UseDurableOutbox();
            o.PublishMessage<PaymentJob>().ToRabbitQueue(_queues[2]).UseDurableOutbox();
        });
        _host = builder.Build();
        await _host.StartAsync();
    }

    private async Task Stop()
    {
        if (_host == null) return;
        await _host.StopAsync();
        _host.Dispose();
        _host = null;
    }

    // Assertions use the stored saga and committed journal, never an in-memory callback.
    private async Task<(CheckoutSaga Saga, Receipt[] Journal)> Observe(Guid id, int handled, int repeats)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        if (handled == 0)
        {
            // Lightweight saga storage creates the table on first use.
            await using var exists = db.CreateCommand($"SELECT to_regclass('{schema}.checkoutsaga_saga') IS NOT NULL");
            while (await exists.ExecuteScalarAsync(limit.Token) is not true)
                await Task.Delay(25, limit.Token);
        }
        while (true)
        {
            await using var cmd = db.CreateCommand($"SELECT body::text FROM {schema}.checkoutsaga_saga WHERE id=$1");
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteScalarAsync(limit.Token) is string json)
            {
                var saga = JsonSerializer.Deserialize<CheckoutSaga>(json)!;
                if (saga.Id != id || saga.Handled > handled || saga.Issued < 1)
                    throw new InvalidOperationException($"Invalid stored state for {fixtures.Cases[id].Name}");
                if (saga.Handled == handled)
                {
                    var journal = await _participants.Read(id);
                    if (journal.Length > saga.Issued + repeats) throw new InvalidOperationException("Extra effect attempt");
                    if (journal.Length == saga.Issued + repeats) return (saga, journal);
                }
            }
            await Task.Delay(25, limit.Token);
        }
    }

    private static Reply Result(Guid id, Receipt[] journal, Op op)
    {
        var receipt = journal.Last(r => r.Op == op);
        return new(id, id, receipt.Notice, 0, receipt.Attempt);
    }

    private static Reply EarlierFailure(Guid id, Receipt[] journal)
    {
        var receipt = journal.Single(r => r.Notice is Notice.ReleaseFailed or Notice.RefundFailed);
        return new(id, id, receipt.Notice, 0, receipt.Attempt);
    }

    private async Task<Trace> Exercise(Guid id, Scenario test, Guid other)
    {
        Console.WriteLine($"Running {test.Name}");
        var handled = 0;
        var repeats = 0;
        Hold? hold = null;
        await Bus.SendAsync(new OpenCheckout(id));
        var (saga, journal) = await Observe(id, handled, repeats);
        var frames = new List<Frame> { new(Step.Start, saga.Current, journal.Length) };
        foreach (var step in test.Steps)
        {
            switch (step)
            {
                case Step.Restart:
                    await Stop();
                    await Start();
                    break;
                case Step.RepeatCharge:
                case Step.RepeatRelease:
                case Step.RepeatRefund:
                    var op = step == Step.RepeatCharge ? Op.Charge :
                        step == Step.RepeatRelease ? Op.Release : Op.Refund;
                    if (!journal.Any(r => r.Op == op)) throw new InvalidOperationException("Missing original command");
                    if (op == Op.Release) await Bus.SendAsync(new StockJob(id, op));
                    else await Bus.SendAsync(new PaymentJob(id, op));
                    repeats++;
                    break;
                case Step.HoldPayment:
                case Step.HoldDeadline:
                    var held = step == Step.HoldPayment ? Result(id, journal, Op.Charge)
                        : new(id, id, Notice.Deadline, CheckoutSaga.Deadline);
                    hold = new Hold(held.Notice);
                    if (!_holds.Active.TryAdd(id, hold)) throw new InvalidOperationException("Repeated hold");
                    await Bus.SendAsync(held);
                    await hold.Parked.Task.WaitAsync(TimeSpan.FromSeconds(45));
                    break;
                case Step.ResumeHeld:
                    hold!.Release.SetResult();
                    handled++;
                    break;
                default:
                    // The fixture controls when a participant's committed answer reaches the saga.
                    // A wrong-order reply is a real charge receipt from a different checkout.
                    var reply = step switch
                    {
                        Step.StaleFailure => EarlierFailure(id, journal),
                        Step.StockReply => Result(id, journal, Op.Reserve),
                        Step.PaymentReply => Result(id, journal, Op.Charge),
                        Step.ReleaseReply => Result(id, journal, Op.Release),
                        Step.RefundReply => Result(id, journal, Op.Refund),
                        Step.ForeignPayment => Result(other, await _participants.Read(other), Op.Charge) with { Id = id },
                        Step.Deadline or Step.ScheduledTimer => new(id, id, Notice.Deadline, CheckoutSaga.Deadline),
                        Step.EarlyTimer => new(id, id, Notice.Deadline, CheckoutSaga.Deadline - 1),
                        Step.Retry => new(id, id, Notice.Redrive, 0),
                        _ => throw new InvalidOperationException($"Unexpected fixture step {step}")
                    };
                    handled++;
                    if (step == Step.ScheduledTimer)
                    {
                        var clock = Stopwatch.StartNew();
                        await Bus.ScheduleAsync(reply, TimerDelay);
                        await Observe(id, handled, repeats);
                        // Allow for clock differences. An immediate send arrives far earlier.
                        if (clock.Elapsed < TimerDelay * 0.75) throw new InvalidOperationException("Timer fired early");
                    }
                    else await Bus.SendAsync(reply);
                    break;
            }
            (saga, journal) = await Observe(id, handled, repeats);
            frames.Add(new(step, saga.Current, journal.Length));
        }
        // Only a rejected write sends the held reply through the handler again.
        return new(test.Name, frames.ToArray(), journal, hold == null ? 0 : hold.Calls - 1);
    }

    public async Task<Trace[]> Run()
    {
        await _participants.Create();
        await Start();
        var ids = fixtures.Cases.ToDictionary(p => p.Value.Name, p => p.Key);
        var traces = new List<Trace>();
        foreach (var test in Scenario.All)
        {
            var trace = await Exercise(ids[test.Name], test, ids["confirmed"]);
            Evidence.Verify(test, trace);
            traces.Add(trace);
        }
        await Stop();
        foreach (var trace in traces)
        {
            var final = await _participants.Read(ids[trace.Name]);
            if (!trace.Journal.SequenceEqual(final)) throw new InvalidOperationException("Late participant effect");
        }
        await using var connection = await new ConnectionFactory { Uri = rabbit }.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        foreach (var queue in _queues)
        {
            var info = await channel.QueueDeclarePassiveAsync(queue);
            if (info.MessageCount != 0 || info.ConsumerCount != 0)
                throw new InvalidOperationException($"Queue still active {queue}");
        }
        return traces.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var hold in _holds.Active.Values) hold.Release.TrySetResult();
        await Stop();
        await using var connection = await new ConnectionFactory { Uri = rabbit }.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        foreach (var queue in _queues) await channel.QueueDeleteAsync(queue);
    }
}
