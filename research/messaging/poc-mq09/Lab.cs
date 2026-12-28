using RabbitMQ.Client;

public sealed record Traffic(string Name, Snapshot Observation);
public sealed record Samples(Traffic[] Traces, Permissions[] Access);

public static class Lab
{
    public static async Task<Samples> Capture()
    {
        var uri = new Uri(Environment.GetEnvironmentVariable("MQ09_AMQP") ?? "");
        if (!uri.IsLoopback || uri.Scheme != "amqp" || !uri.UserInfo.Contains(':'))
            throw new ArgumentException("Use a disposable, loopback AMQP broker");
        var factory = new ConnectionFactory { Uri = uri, AutomaticRecoveryEnabled = false };
        var prefix = $"mq09_{Guid.NewGuid():N}_";
        var exchange = prefix + "shop";
        var tap = prefix + "trace";
        var listeners = new Dictionary<string, string>
        {
            ["sales"] = "orders", ["stock"] = "inventory", ["reports"] = "analytics"
        };
        var queues = listeners.Keys.Append("pending").ToArray();
        var port = int.Parse(Environment.GetEnvironmentVariable("MQ09_MANAGEMENT_PORT") ?? "");
        using var http = Broker.Management(factory, port);
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        var broker = new Broker(channel, prefix, exchange, tap, http, factory.VirtualHost);
        var access = new AccessLab(uri, http, factory.VirtualHost, prefix, exchange);
        var profiles = new List<Permissions>();
        var traces = new List<Traffic>();
        try
        {
            await channel.ExchangeDeclareAsync(exchange, "topic", durable: true, autoDelete: false);
            foreach (var queue in queues)
                await channel.QueueDeclareAsync(prefix + queue, durable: true, exclusive: false, autoDelete: false);
            foreach (var profile in AccessLab.Profiles)
            {
                Console.WriteLine($"Probing {profile}");
                profiles.Add(await access.Measure(profile));
            }

            await channel.QueueDeclareAsync(tap, durable: false, exclusive: true, autoDelete: true);
            await channel.QueueBindAsync(tap, exchange, "#");
            foreach (var group in Fixtures.Traces().GroupBy(t => t.SwapHandlers))
            {
                if (group.Key) (listeners["stock"], listeners["reports"]) = (listeners["reports"], listeners["stock"]);
                await using var hosts = new Services();
                foreach (var (queue, service) in listeners)
                    await hosts.Start(uri, exchange, prefix + queue, service);
                var run = new Experiment(channel, broker, hosts, prefix, exchange, tap, listeners);
                foreach (var t in group)
                {
                    Console.WriteLine($"Capturing {t.Name}");
                    var observed = await run.Run(new Case(t.Name, [], t.Install, t.Send, "", []));
                    traces.Add(new(t.Name, observed));
                }
                await hosts.StopAndVerifyDrained();
            }
        }
        finally
        {
            await using var cleanup = await connection.CreateChannelAsync();
            foreach (var queue in queues) await cleanup.QueueDeleteAsync(prefix + queue);
            await cleanup.ExchangeDeleteAsync(exchange);
        }
        return new(traces.ToArray(), profiles.ToArray());
    }
}
