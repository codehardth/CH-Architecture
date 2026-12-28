using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.RabbitMQ;

public sealed class RetryPayment : Exception;
public sealed record Crash(Guid Id, OrderEvent Payment, Strategy Strategy, Schedule Point);
public sealed record Attempt(string Worker, int Calls, int CasMisses);

public sealed class Flight(OrderEvent message, Strategy strategy, Schedule? pause)
{
    public Guid Id { get; } = Guid.NewGuid();
    public OrderEvent Message => message;
    public int Calls;
    public TaskCompletionSource Parked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<Attempt> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task Hold()
    {
        Parked.TrySetResult();
        await Release.Task.WaitAsync(TimeSpan.FromSeconds(90));
    }

    public async Task Run(Store store, string worker, OrderEvent body)
    {
        var n = Interlocked.Increment(ref Calls);
        if (message != body || n > (pause == Schedule.Retry ? 2 : 1))
            throw new InvalidOperationException("Wrong payload or extra handler call");
        if (pause == Schedule.Retry && n == 1) throw new RetryPayment();
        if (pause != null && pause != Schedule.DuplicateRace) await Hold();
        var misses = await store.Handle(body, strategy, pause == Schedule.DuplicateRace ? Hold : null);
        Done.SetResult(new(worker, n, misses));
    }
}

public sealed record Listener(string Name, Store Store, ConcurrentDictionary<Guid, Flight> Flights, Crash? Crash);

public sealed class OrderHandler
{
    public static async Task Handle(OrderEvent message, Envelope envelope, Listener listener)
    {
        if (listener.Crash is { } crash)
        {
            // Only the disposable child process receives this plan. Exit during
            // inline handling, without returning to Wolverine to acknowledge.
            if (envelope.Id != crash.Id || message != crash.Payment)
                throw new InvalidOperationException("Unexpected message in crash worker");
            if (crash.Point == Schedule.CrashBefore) Environment.Exit(71);
            if (crash.Point == Schedule.CrashStaged)
            {
                await listener.Store.Handle(message, crash.Strategy, () =>
                {
                    // Slot committed, predecessor read, no effect written yet.
                    Environment.Exit(73);
                    return Task.CompletedTask;
                });
                throw new InvalidOperationException("Missed the staged checkpoint");
            }
            if (crash.Point == Schedule.CrashDrain)
            {
                // This version is committed. The next waiting slot is not.
                await listener.Store.Handle(message, crash.Strategy, afterWrite: () => Environment.Exit(74));
                throw new InvalidOperationException("Missed the drain checkpoint");
            }
            await listener.Store.Handle(message, crash.Strategy);
            Environment.Exit(72);
        }

        var flight = listener.Flights[envelope.Id];
        try { await flight.Run(listener.Store, listener.Name, message); }
        catch (RetryPayment) { throw; }
        catch (Exception ex)
        {
            flight.Parked.TrySetException(ex);
            flight.Done.TrySetException(ex);
            throw;
        }
    }
}

public sealed class Consumers(Uri uri, Store store) : IAsyncDisposable
{
    public readonly ConcurrentDictionary<Guid, Flight> Flights = new();
    private readonly List<IHost> _hosts = [];

    public async Task Start(string name, string[] queues, Crash? crash = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(new Listener(name, store, Flights, crash));
        builder.UseWolverine(o =>
        {
            o.ServiceName = name;
            o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
            o.Discovery.DisableConventionalDiscovery().IncludeType<OrderHandler>();
            o.Policies.OnException<RetryPayment>().RetryOnce();
            o.UseRabbitMq(uri).DisableDeadLetterQueueing();
            foreach (var queue in queues)
                o.ListenToRabbitQueue(queue).DefaultIncomingMessage<OrderEvent>().ProcessInline().PreFetchCount(1);
        });
        var host = builder.Build();
        _hosts.Add(host);
        await host.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var flight in Flights.Values) flight.Release.TrySetResult();
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }
        _hosts.Clear();
    }
}
