using Npgsql;
using RabbitMQ.Client;
using Recovery;
using System.Diagnostics;

public sealed class Lab(Settings settings, Scenario[] cases)
{
    public async Task<Sample[]> Run()
    {
        await using var admin = new NpgsqlConnection(settings.Pg);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"create schema {settings.Schema}", admin))
            await create.ExecuteNonQueryAsync();
        try
        {
            await using var db = NpgsqlDataSource.Create(settings.Scoped);
            var store = new Store(db, cases);
            await store.Create();
            return await Run(db, store, new Broker(settings, cases));
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"drop schema {settings.Schema} cascade", admin);
            await drop.ExecuteNonQueryAsync();
            await using var connection = await settings.Factory.CreateConnectionAsync();
            await using var channel = await connection.CreateChannelAsync();
            foreach (var c in cases) await channel.QueueDeleteAsync(c.Queue(settings.Schema));
        }
    }

    private async Task<Sample[]> Run(NpgsqlDataSource db, Store store, Broker broker)
    {
        BrokerState[] parked;
        CommitState[] atKill;
        int[] requeued;
        await using (var connection = await settings.Factory.CreateConnectionAsync())
        await using (var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true)))
        {
            using var worker = Process.Start(new ProcessStartInfo("dotnet")
            {
                ArgumentList = { typeof(Lab).Assembly.Location, "--worker", settings.Schema },
                RedirectStandardOutput = true, UseShellExecute = false
            })!;
            try
            {
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                worker.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == "Wolverine ready") ready.TrySetResult();
                    else if (e.Data != null) Console.WriteLine(e.Data);
                    else ready.TrySetException(new InvalidOperationException("Worker exited unexpectedly"));
                };
                worker.BeginOutputReadLine();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));
                foreach (var c in cases)
                    await broker.Publish(channel, c, Delivery.Original, c.Body(Delivery.Original));
                await Until(async () => await store.Count("select count(distinct slot) from journal where stage='parked'") == cases.Length,
                    "parked handlers");
                parked = await broker.Observe(cases.Select(_ => 1).ToArray(), true);
                atKill = await store.Read();
                Console.WriteLine($"Killing child with {cases.Length} handlers parked");
                worker.Kill();
                await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                if (worker.ExitCode != 137) throw new InvalidOperationException($"Expected SIGKILL, exit {worker.ExitCode}");
            }
            finally
            {
                if (!worker.HasExited)
                {
                    worker.Kill();
                    await worker.WaitForExitAsync();
                }
            }

            await Until(async () =>
            {
                foreach (var c in cases)
                {
                    var q = await channel.QueueDeclarePassiveAsync(c.Queue(settings.Schema));
                    if (q.ConsumerCount != 0 || q.MessageCount != parked[c.Slot - 1].Unacked) return false;
                }
                return true;
            }, "return of unacknowledged deliveries");
            requeued = await broker.Stopped(channel);
            if (!(await store.Read()).SequenceEqual(atKill)) throw new InvalidOperationException("Unexpected commit at exit");
        }

        var pending = await broker.Outage(store);
        await using var rabbit = await settings.Factory.CreateConnectionAsync();
        await using var resumed = await rabbit.CreateChannelAsync(new CreateChannelOptions(true, true));
        var restored = await broker.Stopped(resumed);
        if (!requeued.SequenceEqual(restored)) throw new InvalidOperationException("Queue changed across stop/start");
        if (!(await store.Pending()).SequenceEqual(pending)) throw new InvalidOperationException("Outbox changed");
        foreach (var body in pending)
        {
            var c = cases.Single(c => c.Slot == body.Slot);
            await broker.Publish(resumed, c, Delivery.FollowUp, body);
            await store.Confirm(c.Id(Delivery.FollowUp));
        }
        if ((await store.Pending()).Length != 0) throw new InvalidOperationException("Pending outbox remains");
        var waiting = await broker.Stopped(resumed);
        Console.WriteLine($"Restarting Wolverine with {waiting.Sum()} queued messages");
        using var host = Worker.Build(settings, db, cases, false);
        await host.StartAsync();
        CommitState[] restart, same, fresh;
        BrokerState[] drained;
        try
        {
            restart = await AwaitState(store, 0);
            Console.WriteLine("Restart settled. Replaying identical IDs");
            foreach (var c in cases)
                await broker.Publish(resumed, c, Delivery.Original, c.Body(Delivery.Original));
            await broker.Observe(waiting.Select(n => n + 1).ToArray(), false);
            same = await AwaitState(store, 1);
            Console.WriteLine("Reissuing the same business operation with a fresh ID");
            foreach (var c in cases)
                await broker.Publish(resumed, c, Delivery.Reissued, c.Body(Delivery.Reissued));
            drained = await broker.Observe(waiting.Select(n => n + 2).ToArray(), false);
            fresh = await AwaitState(store, 2);
        }
        finally
        {
            await host.StopAsync();
        }
        if ((await broker.Stopped(resumed)).Any(n => n != 0) || !(await store.Read()).SequenceEqual(fresh) ||
            await store.Count("select count(*) from wolverine_incoming_envelopes where status <> 'Handled'") != 0)
            throw new InvalidOperationException("Unsettled work or late effect");
        return cases.Select((c, i) => new Sample(parked[i], atKill[i], requeued[i],
            pending.Count(p => p.Slot == c.Slot), restored[i], waiting[i], restart[i], same[i], fresh[i], drained[i])).ToArray();
    }

    private async Task<CommitState[]> AwaitState(Store store, int phase)
    {
        CommitState[] rows = [];
        await Until(async () =>
        {
            rows = await store.Read();
            return cases.All(c =>
            {
                var r = rows[c.Slot - 1];
                var original = c.Listener == Listener.Buffered ? 0 : 1;
                if (phase > 0 && c.Listener != Listener.Durable) original++;
                return r.FollowUpFinished == 1 && r.Finished == original &&
                    r.ReissuedFinished == (phase == 2 ? 1 : 0) &&
                    (c.Listener != Listener.Durable || r.Inbox == "Handled");
            });
        }, $"completion phase {phase}", () => string.Join("\n", rows.Select((r, i) => $"{i + 1} {r}")));
        return rows;
    }

    private static async Task Until(Func<Task<bool>> ready, string step, Func<string>? describe = null)
    {
        var clock = Stopwatch.StartNew();
        while (!await ready())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(60))
                throw new TimeoutException($"Timed out waiting for {step}. {describe?.Invoke()}");
            await Task.Delay(100);
        }
    }
}
