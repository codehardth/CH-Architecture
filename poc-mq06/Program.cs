using RabbitMQ.Client;

if (args is ["--replay"])
{
    await Evidence.Replay();
    return;
}
if (args is not (["--check"] or ["--write"]))
    throw new ArgumentException("Use --replay for saved snapshots, --check for live verification or --write to refresh evidence.");
static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Set {name} for a disposable test broker.");

var uri = new Uri(Required("MQ06_AMQP"));
var factory = new ConnectionFactory { Uri = uri };
var prefix = $"mq06_{Guid.NewGuid():N}_";
var exchange = prefix + "shop";
var tap = prefix + "trace";
var listeners = new Dictionary<string, string>
{
    ["sales"] = "orders", ["stock"] = "inventory", ["ledger"] = "billing", ["reports"] = "analytics"
};
using var http = Broker.Management(factory, int.Parse(Required("MQ06_MANAGEMENT_PORT")));
await using var connection = await factory.CreateConnectionAsync();
await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
var broker = new Broker(channel, prefix, exchange, tap, http, factory.VirtualHost);
var queues = listeners.Keys.Append("pending").Select(queue => prefix + queue).ToArray();
var rows = new List<Result>();
try
{
    await channel.ExchangeDeclareAsync(exchange, "topic", durable: true, autoDelete: false);
    await channel.QueueDeclareAsync(tap, durable: false, exclusive: true, autoDelete: true);
    await channel.QueueBindAsync(tap, exchange, "#");
    foreach (var queue in queues)
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);

    await using var services = new Services();
    foreach (var (queue, service) in listeners)
        await services.Start(uri, exchange, prefix + queue, service);
    var experiment = new Experiment(channel, broker, services, prefix, exchange, tap, listeners);
    foreach (var scenario in Cases.All())
    {
        Console.WriteLine($"Running {scenario.Name}");
        var observed = await experiment.Run(scenario);
        rows.Add(Evidence.Evaluate(scenario, observed));
    }
    await services.StopAndVerifyDrained();
}
finally
{
    // A channel exception during a negative test can close the original channel.
    await using var cleanup = await connection.CreateChannelAsync();
    foreach (var queue in queues) await cleanup.QueueDeleteAsync(queue);
    await cleanup.ExchangeDeleteAsync(exchange);
}
await Evidence.Report(rows, args[0] == "--write");
