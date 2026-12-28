using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using System.Text.Json;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

if (args is not (["--check"] or ["--write"]))
    throw new ArgumentException("Use --check to replay the evidence or --write to refresh it.");
static string Required(string key) => Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Set {key} for an isolated test service.");

var pg = Required("MQ04_PG");
var amqp = new Uri(Required("MQ04_AMQP"));
var schema = $"mq04_{Guid.NewGuid():N}";
var keyedQueue = schema + "_keyed";
var probes = Scenario.All().Select((test, index) => new Probe(test, index + 1)).ToArray();

await using var rabbit = await new ConnectionFactory { Uri = amqp }.CreateConnectionAsync();
await using var channel = await rabbit.CreateChannelAsync(new CreateChannelOptions(true, true));
await using var admin = new NpgsqlConnection(pg);
await admin.OpenAsync();
await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin))
    await create.ExecuteNonQueryAsync();
try
{
    await using var db = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(pg) { SearchPath = schema }.ToString());
    await using (var setup = db.CreateCommand("""
        CREATE TABLE effects (
            consumer text NOT NULL, tenant text NOT NULL, operation text NOT NULL,
            units int NOT NULL, probe int NOT NULL
        );
        CREATE TABLE receipts (LIKE effects, PRIMARY KEY (consumer, tenant, operation));
        """))
        await setup.ExecuteNonQueryAsync();

    var builder = Host.CreateApplicationBuilder();
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    builder.Services.AddSingleton(new Consumer(db, probes));
    builder.Services.AddResourceSetupOnStartup();
    builder.UseWolverine(o =>
    {
        o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
        o.Discovery.DisableConventionalDiscovery().IncludeType<ReservationHandler>();
        o.PersistMessagesWithPostgresql(pg, schema);
        o.Durability.Mode = DurabilityMode.Solo;
        o.Durability.KeepAfterMessageHandling = TimeSpan.FromMinutes(10);
        o.Durability.DeduplicationWindow = TimeSpan.FromMinutes(10);
        o.Policies.OnException<InjectedFailure>().RetryOnce();
        o.UseRabbitMq(amqp).AutoProvision();
        o.ListenToRabbitQueue(schema).DefaultIncomingMessage<Reservation>()
            .UseDurableInbox().MaximumParallelMessages(4);
        o.ListenToRabbitQueue(keyedQueue).DefaultIncomingMessage<KeyedReservation>()
            .UseDurableInbox().MaximumParallelMessages(4);
    });

    using var host = builder.Build();
    await host.StartAsync();
    try
    {
        foreach (var probe in probes)
        {
            var test = probe.Case;
            Console.WriteLine($"{probe.Number}. {test.Guard} / {test.Name}");
            var keyed = test.Guard == Guard.WolverineKey;
            foreach (var item in test.Deliveries)
            {
                var props = new BasicProperties
                {
                    ContentType = "application/json", MessageId = item.Id.ToString(), Persistent = true,
                    Headers = new Dictionary<string, object?> { ["id"] = item.Id.ToString() }
                };
                var body = keyed ? JsonSerializer.SerializeToUtf8Bytes(new KeyedReservation(item.Request))
                                 : JsonSerializer.SerializeToUtf8Bytes(item.Request);
                await channel.BasicPublishAsync("", keyed ? keyedQueue : schema, true, props, body);
                if (test.InFlight && item == test.Deliveries[0])
                {
                    // Only send the second envelope while the first effect is uncommitted.
                    await probe.InTransaction.Task.WaitAsync(TimeSpan.FromSeconds(20));
                }
                else if (!test.Race)
                {
                    await WaitForInbox(db, [item.Id]);
                }
            }
            if (test.InFlight) probe.AllowCommit.TrySetResult();
            if (test.Race || test.InFlight) await WaitForInbox(db, test.Deliveries.Select(d => d.Id).ToArray());
        }
    }
    finally
    {
        await host.StopAsync();
    }

    foreach (var queue in new[] { schema, keyedQueue })
    {
        var state = await channel.QueueDeclarePassiveAsync(queue);
        if (state.MessageCount != 0 || state.ConsumerCount != 0)
            throw new InvalidOperationException($"Queue did not drain: {queue}");
    }
    await Evidence.Verify(db, probes, args[0] == "--write");
}
finally
{
    // Only objects named with this run's random prefix belong to the fixture.
    await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
    await drop.ExecuteNonQueryAsync();
    foreach (var queue in new[] { schema, keyedQueue })
        await channel.QueueDeleteAsync(queue);
}

static async Task WaitForInbox(NpgsqlDataSource db, Guid[] ids)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await using var cmd = db.CreateCommand("""
        SELECT count(*) FROM wolverine_incoming_envelopes WHERE id = ANY(@ids) AND status = 'Handled'
        """);
    cmd.Parameters.AddWithValue("ids", ids);
    while ((long)(await cmd.ExecuteScalarAsync(deadline.Token))! != ids.Length)
        await Task.Delay(40, deadline.Token);
}
