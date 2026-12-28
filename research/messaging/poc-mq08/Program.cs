using Npgsql;

AuditChecks.Run();
if (args is ["--replay"])
{
    Evidence.Replay();
    return;
}
if (args is not (["--check"] or ["--write"])) throw new ArgumentException("Use --check, --write or --replay");
static string Required(string key) => Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Set {key} for an isolated lab.");

var pg = Required("MQ08_PG");
var rabbit = new Uri(Required("MQ08_AMQP"));
var schema = $"mq08_{Guid.NewGuid():N}";
var scoped = new NpgsqlConnectionStringBuilder(pg) { SearchPath = schema }.ToString();
await using var admin = new NpgsqlConnection(pg);
await admin.OpenAsync();
await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin))
    await create.ExecuteNonQueryAsync();
try
{
    await using var db = NpgsqlDataSource.Create(scoped);
    var fixtures = new Fixtures(Scenario.All.ToDictionary(_ => Guid.NewGuid()));
    await using var lab = new Lab(pg, rabbit, schema, db, fixtures);
    Evidence.Compare(await lab.Run(), args is ["--write"]);
}
finally
{
    await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
    await drop.ExecuteNonQueryAsync();
}
