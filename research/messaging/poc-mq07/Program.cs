using Npgsql;
using RabbitMQ.Client;
using System.Text.Json;
using System.Text.RegularExpressions;

static string Required(string key) => Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Set {key} for an isolated test service.");

if (args is not (["--check"] or ["--write"] or ["--worker"] or ["--replay"]))
    throw new ArgumentException("Use --check, --replay or --write");
if (args is not ["--worker"]) Evidence.CheckPolicy();
if (args is ["--replay"])
{
    Evidence.Replay();
    return;
}

var child = args is ["--worker"];
var schema = child ? Required("MQ07_SCHEMA") : $"mq07_{Guid.NewGuid():N}";
if (!Regex.IsMatch(schema, @"\Amq07_[a-f0-9]{32}\z")) throw new InvalidOperationException("Invalid lab schema");
var uri = new Uri(Required("MQ07_AMQP"));
var pg = Required("MQ07_PG");
var scoped = new NpgsqlConnectionStringBuilder(pg) { SearchPath = schema }.ToString();
await using var db = NpgsqlDataSource.Create(scoped);
var store = new Store(db);
if (child)
{
    var crash = JsonSerializer.Deserialize<Crash>(Required("MQ07_CRASH"))!;
    await using var worker = new Consumers(uri, store);
    await worker.Start("Disposable", [Required("MQ07_QUEUE")], crash);
    await Task.Delay(TimeSpan.FromSeconds(35));
    throw new TimeoutException("Expected child crash did not occur");
}

await using var rabbit = await new ConnectionFactory { Uri = uri }.CreateConnectionAsync();
await using var channel = await rabbit.CreateChannelAsync(new CreateChannelOptions(true, true));
await using var admin = new NpgsqlConnection(pg);
await admin.OpenAsync();
await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin))
    await create.ExecuteNonQueryAsync();
try
{
    await store.Setup();
    var hosts = new Consumers(uri, store);
    var lab = new Lab(channel, hosts, store, schema);
    var results = new List<Observation>();
    try
    {
        await using (hosts)
        {
            await lab.Start();
            foreach (var test in Scenario.All)
            {
                Console.WriteLine($"Running {test.Name}");
                var result = await lab.Run(test, results.Count);
                Evidence.Verify(test, result);
                results.Add(result);
            }
        }
        await lab.CheckDrained();
        Evidence.Compare(results.ToArray(), args is ["--write"]);
    }
    finally { await lab.DeleteQueues(); }
}
finally
{
    await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
    await drop.ExecuteNonQueryAsync();
}
