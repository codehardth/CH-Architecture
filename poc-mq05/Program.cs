using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

if (args is not (["--check"] or ["--write"]))
    throw new ArgumentException("Use --check or --write");
static string Required(string key) => Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Set {key} for an isolated test service.");

var pg = Required("MQ05_PG");
var amqp = new Uri(Required("MQ05_AMQP"));
var schema = $"mq05_{Guid.NewGuid():N}";
var dlq = new DeadLetterQueue(schema + "_errors", DeadLetterQueueMode.Native);
var probes = Scenario.All().Select((test, i) => new Probe(test, $"{schema}_{i+1}", i+1)).ToArray();
// Send a healthy reservation to the same listener after a failed reservation exhausts its budget.
var followups = probes.Where(p => p.Case is { Fault: Failure.Transient, Failures: 3 })
    .Select((p, i) => new Probe(new Scenario($"after {p.Case.Name}", p.Case.Mode), p.Queue, probes.Length + i + 1))
    .ToArray();
var all = probes.Concat(followups).ToArray();
var byId = all.ToDictionary(p => p.Id);
var factory = new ConnectionFactory { Uri = amqp };
using var broker = new Broker(factory, int.Parse(Required("MQ05_MANAGEMENT_PORT")));
await using var rabbit = await factory.CreateConnectionAsync();
await using var channel = await rabbit.CreateChannelAsync(new CreateChannelOptions(true, true));
await using var admin = new NpgsqlConnection(pg);
await admin.OpenAsync();
await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin))
    await create.ExecuteNonQueryAsync();
try
{
    var scoped = new NpgsqlConnectionStringBuilder(pg) { SearchPath = schema }.ToString();
    await using var db = NpgsqlDataSource.Create(scoped);
    await using (var setup = db.CreateCommand("CREATE TABLE effects (id uuid NOT NULL, units int NOT NULL)"))
        await setup.ExecuteNonQueryAsync();
    var builder = Host.CreateApplicationBuilder();
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    builder.Services.AddSingleton(new Worker(db, byId));
    builder.Services.AddResourceSetupOnStartup();
    builder.UseWolverine(o =>
    {
        o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
        o.Discovery.DisableConventionalDiscovery().IncludeType<ReservationHandler>();
        o.PersistMessagesWithPostgresql(scoped, schema);
        o.Durability.Mode = DurabilityMode.Solo;
        o.Durability.KeepAfterMessageHandling = TimeSpan.FromMinutes(10);
        o.Policies.OnException<Transient>().RetryTimes(2).Then.MoveToErrorQueue();
        o.Policies.OnException<Permanent>().MoveToErrorQueue();

        // Negative controls intentionally use different policies.
        o.Policies.OnException<Misclassified>().RetryOnce().Then.MoveToErrorQueue();
        o.Policies.OnException<ShortBudget>().RetryOnce().Then.MoveToErrorQueue();
        o.Policies.OnException<ExcessBudget>().RetryTimes(3).Then.MoveToErrorQueue();
        o.Policies.OnException<Dropped>().Discard();

        o.UseRabbitMq(amqp).AutoProvision().CustomizeDeadLetterQueueing(dlq);
        foreach (var p in probes)
        {
            var listener = o.ListenToRabbitQueue(p.Queue).DefaultIncomingMessage<Reserve>().PreFetchCount(1);
            switch (p.Case.Mode)
            {
                case Listener.Inline: listener.ProcessInline(); break;
                case Listener.Durable: listener.UseDurableInbox(); break;
                case Listener.Buffered: listener.BufferedInMemory(); break;
            }
            if (!p.Case.UsesRabbitLetters) listener.DisableDeadLetterQueueing();
            listener.UseInterop((_, mapper) => mapper.MapIncomingProperty(e => e.CorrelationId!, (envelope, props) =>
            {
                envelope.CorrelationId = props.CorrelationId;
                if (Guid.TryParse(props.MessageId, out var id) && byId.TryGetValue(id, out var probe))
                    Interlocked.Increment(ref probe.Received);
            }));
        }
    });
    using var host = builder.Build();
    // Requeue a delivery before the Wolverine listener starts, with no competing consumers.
    foreach (var p in probes.Where(p => p.Case.Requeued)) await Broker.RequeueOnce(channel, p);
    await host.StartAsync();
    Storage parked;
    Dictionary<string, Counters> before, after, recovery;
    try
    {
        foreach (var p in probes.Where(p => !p.Case.Requeued)) await Broker.Publish(channel, p);
        await Task.WhenAll(probes.Select(p => p.Entered.Task)).WaitAsync(TimeSpan.FromSeconds(45));
        before = await broker.WaitFor(probes, (p, c) => c.Deliveries == 1 && c.Acks + c.Unacked == 1
            && c.Ready == 0 && (p.Case.Mode == Listener.Inline || c.Acks == 1), "first handler entry");
        parked = await Storage.Read(db);
        Console.WriteLine($"Handler checkpoint. Inbox rows {parked.Inbox.Count}, effects {parked.Effects.Count}");
        foreach (var p in probes) p.Release.TrySetResult();

        await Storage.AwaitTerminal(db, channel, dlq.QueueName, probes);
        after = await broker.WaitFor(probes, (p, c) => c.Deliveries == 1 && c.Unacked == 0 &&
            c.Ready == 0 && (c.Acks == 1 || p.Case.ExpectsReject), "terminal delivery");

        foreach (var p in followups)
        {
            p.Release.TrySetResult();
            await Broker.Publish(channel, p);
        }
        await Storage.AwaitTerminal(db, channel, dlq.QueueName, all);
        recovery = await broker.WaitFor(followups, (p, c) => c.Deliveries == 2 && c.Unacked == 0 &&
            c.Ready == 0 && c.Acks == after[p.Queue].Acks + 1, "healthy follow-up");
    }
    finally
    {
        foreach (var p in all) p.Release.TrySetResult();
        await host.StopAsync();
    }
    foreach (var p in probes)
    {
        var queue = await channel.QueueDeclarePassiveAsync(p.Queue);
        if (queue.MessageCount != 0 || queue.ConsumerCount != 0)
            throw new InvalidOperationException($"Listener did not drain for {p.Case.Name}");
    }
    var final = await Storage.Read(db);
    var letters = await Broker.ReadLetters(channel, dlq.QueueName, byId);
    await Evidence.Verify(probes, followups, parked, final, letters, before, after, recovery, args[0] == "--write");
}
finally
{
    await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
    await drop.ExecuteNonQueryAsync();
    foreach (var queue in probes.Select(p => p.Queue).Append(dlq.QueueName))
        await channel.QueueDeleteAsync(queue);
    await channel.ExchangeDeleteAsync(dlq.ExchangeName);
}
