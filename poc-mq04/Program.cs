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
var sqlQueue = schema + "_sql";
string[] queues = [schema, keyedQueue, sqlQueue];
var probes = Scenario.All().Select((test, index) => new Probe(test, index + 1)).ToArray();
var byId = probes.SelectMany(p => p.Case.Deliveries.Select(d => d.Id).Distinct().Select(id => (id, p)))
    .ToDictionary(x => x.id, x => x.p);

await using var rabbit = await new ConnectionFactory { Uri = amqp }.CreateConnectionAsync();
await using var channel = await rabbit.CreateChannelAsync(new CreateChannelOptions(true, true));
await using var admin = new NpgsqlConnection(pg);
await admin.OpenAsync();
await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin))
    await create.ExecuteNonQueryAsync();
try
{
    // Wolverine shares the search path so that the transaction it opens finds the fixture tables.
    var scoped = new NpgsqlConnectionStringBuilder(pg) { SearchPath = schema }.ToString();
    await using var db = NpgsqlDataSource.Create(scoped);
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
        o.PersistMessagesWithPostgresql(scoped, schema);
        o.Durability.Mode = DurabilityMode.Solo;
        o.Durability.KeepAfterMessageHandling = TimeSpan.FromMinutes(10);
        o.Durability.DeduplicationWindow = TimeSpan.FromMinutes(10);
        o.Policies.OnException<InjectedFailure>().RetryOnce();
        // Dead letters go to this run's schema. The default is a shared queue that outlives the run.
        o.UseRabbitMq(amqp).AutoProvision().DisableDeadLetterQueueing();
        Listen<Reservation>(schema);
        Listen<KeyedReservation>(keyedQueue);
        Listen<TransactionalReservation>(sqlQueue);

        // The mapper sees every broker delivery, including replays that the inbox then discards.
        void Listen<T>(string queue) => o.ListenToRabbitQueue(queue).DefaultIncomingMessage<T>()
            .UseDurableInbox().MaximumParallelMessages(4)
            .UseInterop((_, mapper) => mapper.MapIncomingProperty(e => e.CorrelationId!, (envelope, props) =>
            {
                envelope.CorrelationId = props.CorrelationId;
                if (Guid.TryParse(props.MessageId, out var id) && byId.TryGetValue(id, out var probe))
                    Interlocked.Increment(ref probe.Received);
            }));
    });

    using var host = builder.Build();
    await host.StartAsync();
    try
    {
        foreach (var probe in probes)
        {
            var test = probe.Case;
            Console.WriteLine($"{probe.Number}. {test.Guard} / {test.Name}");
            var queue = test.Guard switch
            {
                Guard.WolverineKey => keyedQueue, Guard.SqlTransaction => sqlQueue, _ => schema
            };
            var published = 0;
            foreach (var item in test.Deliveries)
            {
                var props = new BasicProperties
                {
                    ContentType = "application/json", MessageId = item.Id.ToString(), Persistent = true,
                    Headers = new Dictionary<string, object?> { ["id"] = item.Id.ToString() }
                };
                var body = test.Guard switch
                {
                    Guard.WolverineKey => JsonSerializer.SerializeToUtf8Bytes(new KeyedReservation(item.Request)),
                    Guard.SqlTransaction => JsonSerializer.SerializeToUtf8Bytes(new TransactionalReservation(item.Request)),
                    _ => JsonSerializer.SerializeToUtf8Bytes(item.Request)
                };
                await channel.BasicPublishAsync("", queue, true, props, body);
                published++;
                // A replayed ID already has a handled inbox row, so its arrival needs its own signal.
                await WaitUntil(() => Task.FromResult(Volatile.Read(ref probe.Received) >= published));
                if (test.InFlight && item == test.Deliveries[0])
                {
                    // Only send the second envelope while the first effect is uncommitted.
                    await probe.InTransaction.Task.WaitAsync(TimeSpan.FromSeconds(20));
                }
                else if (test.InFlight && test.Guard == Guard.SqlTransaction)
                {
                    // The second claim cannot finish before the first commits. Release only once it is blocked.
                    await WaitForBlockedClaim(db, schema);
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

    foreach (var queue in queues)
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
    foreach (var queue in queues)
        await channel.QueueDeleteAsync(queue);
}

static async Task WaitForInbox(NpgsqlDataSource db, Guid[] ids)
{
    await using var cmd = db.CreateCommand("""
        SELECT count(*) FROM wolverine_incoming_envelopes WHERE id = ANY(@ids) AND status = 'Handled'
        """);
    cmd.Parameters.AddWithValue("ids", ids);
    await WaitUntil(async () => (long)(await cmd.ExecuteScalarAsync())! == ids.Length);
}

static async Task WaitForBlockedClaim(NpgsqlDataSource db, string schema)
{
    await using var cmd = db.CreateCommand("""
        SELECT count(*) FROM pg_stat_activity
        WHERE cardinality(pg_blocking_pids(pid)) > 0 AND position(@schema in query) > 0
          AND query LIKE '%wolverine_deduplication%'
        """);
    cmd.Parameters.AddWithValue("schema", schema);
    // Stay under the 30 seconds for which the first handler holds its transaction.
    await WaitUntil(async () => (long)(await cmd.ExecuteScalarAsync())! == 1, 20);
}

static async Task WaitUntil(Func<Task<bool>> ready, int seconds = 45)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
    while (!await ready()) await Task.Delay(40, deadline.Token);
}
