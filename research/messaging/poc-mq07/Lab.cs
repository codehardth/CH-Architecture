using RabbitMQ.Client;
using System.Diagnostics;
using System.Text.Json;

public sealed class Lab(IChannel channel, Consumers consumers, Store store, string schema)
{
    private readonly string _serial = schema + "_serial";
    private readonly string _parallel = schema + "_parallel";
    private readonly string _join = schema + "_join";
    private readonly HashSet<string> _queues = [];
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(45);

    private async Task Declare(string queue)
    {
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "classic" });
        _queues.Add(queue);
    }

    private async Task WaitQueue(string queue, int listeners, int ready = 0)
    {
        using var timeout = new CancellationTokenSource(Limit);
        while (true)
        {
            var q = await channel.QueueDeclarePassiveAsync(queue, timeout.Token);
            if (q.ConsumerCount == listeners && q.MessageCount == ready) return;
            await Task.Delay(40, timeout.Token);
        }
    }

    public async Task Start()
    {
        foreach (var q in new[] { _serial, _parallel, _join }) await Declare(q);
        await consumers.Start("First", [_serial, _parallel, _join]);
        await consumers.Start("Second", [_parallel]);
        await WaitQueue(_serial, 1);
        await WaitQueue(_parallel, 2);
        await WaitQueue(_join, 1);
    }

    private async Task<Flight> Send(string queue, OrderEvent body, Strategy strategy, Schedule? pause = null)
    {
        var flight = new Flight(body, strategy, pause);
        if (!consumers.Flights.TryAdd(flight.Id, flight)) throw new InvalidOperationException("Repeated ID");
        var props = new BasicProperties
        {
            ContentType = "application/json", MessageId = flight.Id.ToString(), Persistent = true,
            Headers = new Dictionary<string, object?> { ["id"] = flight.Id.ToString() }
        };
        await channel.BasicPublishAsync("", queue, true, props, JsonSerializer.SerializeToUtf8Bytes(body));
        return flight;
    }

    // The parent owns the AMQP channel. The child has its own connection and can
    // only exit successfully at the designated checkpoint with the expected ID.
    private async Task CrashOnce(string queue, Crash plan)
    {
        var launch = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        launch.ArgumentList.Add(typeof(Lab).Assembly.Location);
        launch.ArgumentList.Add("--worker");
        launch.Environment["MQ07_QUEUE"] = queue;
        launch.Environment["MQ07_SCHEMA"] = schema;
        launch.Environment["MQ07_CRASH"] = JsonSerializer.Serialize(plan);
        using var proc = Process.Start(launch) ?? throw new InvalidOperationException("Child did not start");
        try
        {
            await proc.WaitForExitAsync().WaitAsync(Limit);
            var expected = plan.Point switch
            {
                Schedule.CrashBefore => 71, Schedule.CrashAfter => 72, Schedule.CrashStaged => 73,
                Schedule.CrashDrain => 74,
                _ => throw new InvalidOperationException("Unknown crash point")
            };
            if (proc.ExitCode != expected)
                throw new InvalidOperationException($"Unexpected child exit {proc.ExitCode}");
        }
        finally
        {
            if (!proc.HasExited) proc.Kill();
        }
        // Exactly one confirmed publish. Wait for that message to return to ready.
        await WaitQueue(queue, 0, 1);
    }

    public async Task<Observation> Run(Scenario test, int index)
    {
        var (name, schedule, strategy, _, _) = test;
        var id = $"order-{index}";
        var other = id + "-other";
        await store.Create(id);
        var created = new OrderEvent(id, 1, "OrderCreated", 1);
        var paid = new OrderEvent(id, 2, "OrderPaid", 1);
        var shipped = new OrderEvent(id, 3, "OrderShipped", 1);
        var attempts = new List<Attempt>();
        History? checkpoint = null, second = null;
        var differentWorkers = false;
        var recovered = false;
        var route = schedule switch
        {
            Schedule.ParallelClean or Schedule.Parallel or Schedule.Retry or Schedule.DuplicateRace or Schedule.OtherKey => _parallel,
            Schedule.Join => _join,
            _ => _serial
        };

        async Task<Attempt> Finish(Flight f)
        {
            var result = await f.Done.Task.WaitAsync(Limit);
            attempts.Add(result);
            return result;
        }

        async Task<Attempt> Deliver(OrderEvent e) => await Finish(await Send(route, e, strategy));

        var count = (await channel.QueueDeclarePassiveAsync(route)).ConsumerCount;
        await Deliver(created);
        switch (schedule)
        {
            case Schedule.ParallelClean:
            case Schedule.Serial:
                await Deliver(paid);
                await Deliver(shipped);
                break;
            case Schedule.Gap:
            case Schedule.Reversed:
                await Deliver(shipped);
                checkpoint = await store.Read(id);
                if (schedule == Schedule.Reversed) await Deliver(paid);
                break;
            case Schedule.Conflict:
                await Deliver(paid);
                await Deliver(paid with { Units = 99 });
                await Deliver(shipped);
                break;
            case Schedule.CrashBefore:
            case Schedule.CrashStaged:
            case Schedule.CrashAfter:
            case Schedule.CrashDrain:
                // The shipment is acknowledged while its slot waits for the payment.
                if (schedule == Schedule.CrashDrain) await Deliver(shipped);
                route = schema + "_restart_" + index;
                await Declare(route);
                var outstanding = await Send(route, paid, strategy);
                await CrashOnce(route, new(outstanding.Id, paid, strategy, schedule));
                checkpoint = await store.Read(id);
                await consumers.Start("Replacement" + index, [route]);
                await Finish(outstanding);
                recovered = true;
                if (schedule != Schedule.CrashDrain) await Deliver(shipped);
                break;
            default:
                var first = await Send(route, paid, strategy, schedule);
                await first.Parked.Task.WaitAsync(Limit);
                if (schedule == Schedule.Join)
                {
                    await WaitQueue(route, 1);
                    await consumers.Start("Joining", [route]);
                    await WaitQueue(route, 2);
                    count = (await channel.QueueDeclarePassiveAsync(route)).ConsumerCount;
                }
                if (schedule == Schedule.OtherKey) await store.Create(other);
                var overtaking = schedule switch
                {
                    Schedule.DuplicateRace => paid,
                    Schedule.OtherKey => created with { OrderId = other },
                    _ => shipped
                };
                var winner = await Deliver(overtaking);
                checkpoint = await store.Read(id);
                first.Release.TrySetResult();
                var held = await Finish(first);
                differentWorkers = winner.Worker != held.Worker;
                if (schedule == Schedule.OtherKey)
                {
                    await Deliver(paid with { OrderId = other });
                    await Deliver(shipped with { OrderId = other });
                    second = await store.Read(other);
                }
                if (schedule is Schedule.OtherKey or Schedule.DuplicateRace) await Deliver(shipped);
                break;
        }

        var history = await store.Read(id);
        return new(name, schedule, strategy, count, attempts.Count, attempts.Sum(a => a.Calls - 1),
            attempts.Sum(a => a.CasMisses), differentWorkers, recovered,
            checkpoint, history, second, Policy.Evaluate(strategy, count, history));
    }

    public async Task CheckDrained()
    {
        foreach (var q in _queues) await WaitQueue(q, 0);
        foreach (var flight in consumers.Flights.Values)
        {
            var attempt = await flight.Done.Task.WaitAsync(Limit);
            if (flight.Calls != attempt.Calls) throw new InvalidOperationException("Unexpected extra delivery");
        }
    }

    public async Task DeleteQueues()
    {
        foreach (var q in _queues) await channel.QueueDeleteAsync(q);
    }
}
