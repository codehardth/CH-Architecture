using System.Text;
using System.Text.Json;
using Access;
using Npgsql;
using Study;

if (args is not (["--check"] or ["--live"] or ["--write"] or ["--live", "--example"] or ["--write", "--example"])) return 2;
var plan = Plan.All();
if (plan.Length != 41 || plan.Select(x => (x.Study, x.Trial.Name, x.Guard)).Distinct().Count() != 41)
    throw new InvalidDataException("Wrong case matrix");
await Controls.Offline();
var records = new List<Observation>();
var write = args[0] == "--write";
if (args[0] == "--check")
{
    foreach (var study in plan.Select(x => x.Study).Distinct())
        records.AddRange(File.ReadAllLines(PathOf(study, "evidence.jsonl"))
            .Select(line => JsonSerializer.Deserialize<Observation>(line, Input.Json)!));
}
else
{
    var input = JsonSerializer.Deserialize<Input>(Console.In.ReadToEnd(), Input.Json)!;
    var pg = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ACCESS_PG") ?? "");
    var amqp = new Uri(Environment.GetEnvironmentVariable("ACCESS_AMQP") ?? "");
    if (pg.Host != "127.0.0.1" || amqp.Host != "127.0.0.1" || amqp.Scheme != "amqp")
        throw new InvalidDataException("Only disposable loopback services are supported");
    var schema = "access_" + Guid.NewGuid().ToString("N");
    await using var admin = new NpgsqlConnection(pg.ConnectionString);
    await admin.OpenAsync();
    await using var create = new NpgsqlCommand($"create schema {schema}", admin);
    await create.ExecuteNonQueryAsync();
    try
    {
        pg.SearchPath = schema;
        pg.ApplicationName = schema;
        await using var db = NpgsqlDataSource.Create(pg.ConnectionString);
        var store = new Store(db);
        await store.Seed(input);
        await using var host = await Entrypoints.Start(store, input, amqp, schema);
        foreach (var run in plan)
        {
            var api = await Observe(store, () => host.Http(run));
            var ticket = await host.Bind(run);
            var worker = await Observe(store, () => host.Send(ticket, run.Trial.Target, run.Trial.Who));
            records.Add(new(run.Study, run.Trial.Name, run.Guard.ToString(), api, worker));
        }
        var valid = plan.Single(x => x.Trial.Name == "authorized service");
        var target = valid.Trial.Target;
        var once = await host.Bind(valid);
        Check(await Observe(store, () => host.Send(once, target, "inventory")), valid);
        await Reject(once, target);
        await Reject(Guid.NewGuid(), target);
        foreach (var change in new[] { target with { Id = 7 }, target with { Tenant = "south" },
                     target with { Action = "read" }, target with { DeclaredTenant = "south" } })
        {
            var key = await host.Bind(valid);
            await Reject(key, change);
            await Reject(key, target);
        }
        async Task Reject(Guid ticket, Target request)
        {
            var row = await Observe(store, () => host.Send(ticket, request, "inventory"));
            if (row.Reply != new Reply(401, "Unbound") || row.Changed.Length != 0)
                throw new InvalidDataException("Unexpected ticket reuse");
        }
        await Controls.Races(db, store, host, input);
        if (args.Length == 2) await Examples.Verify(store, host, input);
        await using var pending = db.CreateCommand("select count(*) from tickets");
        if ((long)(await pending.ExecuteScalarAsync())! != 0) throw new InvalidDataException("Unused ticket");
        Console.WriteLine("Verified 11 additional RabbitMQ deliveries including consumed and mismatched tickets.");
    }
    finally
    {
        await using var drop = new NpgsqlCommand($"drop schema {schema} cascade", admin);
        await drop.ExecuteNonQueryAsync();
    }
}

if (records.Count != plan.Length) throw new InvalidDataException("Missing observations");
foreach (var (run, observation) in plan.Zip(records))
{
    if (observation.Study != run.Study || observation.Name != run.Trial.Name || observation.Guard != run.Guard.ToString())
        throw new InvalidDataException("Trial mismatch");
    Check(observation.Api, run);
    Check(observation.Worker, run);
}
foreach (var group in records.GroupBy(x => x.Study))
{
    var report = new StringBuilder();
    report.AppendLine($"# IAM{group.Key} · Paired observations");
    report.AppendLine();
    report.AppendLine("[Method](../README.md) · [Payload markers and committed changes](evidence.jsonl)");
    report.AppendLine();
    report.AppendLine("| Case | Guard | HTTP | RabbitMQ decision | Write increments per path |");
    report.AppendLine("|---|---|---|---|---:|");
    foreach (var x in group)
        report.AppendLine($"| {x.Name} | {x.Guard} | {x.Api.Reply.Status} {x.Api.Reply.Reason} | " +
            $"{x.Worker.Reply.Status} {x.Worker.Reply.Reason} | {x.Worker.Changed.Length} |");
    Save(PathOf(group.Key, "outcomes.md"), report.ToString(), write);
    Save(PathOf(group.Key, "evidence.jsonl"), string.Concat(group.Select(x =>
        JsonSerializer.Serialize(x, Input.Json) + "\n")), write);
    Console.WriteLine($"IAM{group.Key} {args[0]} verified {group.Count()} pairs including {group.Count(x => x.Guard != "Full")} negative controls.");
}
return 0;

static string PathOf(string study, string file) => $"../poc-iam{study}/results/{file}";

static async Task<Observed> Observe(Store store, Func<Task<Reply>> action)
{
    var before = await store.Snapshot();
    var reply = await action();
    var after = await store.Snapshot();
    if (before.Length != 8 || after.Length != 8) throw new InvalidDataException("Unexpected order count");
    var changed = before.Zip(after, (a, b) => a.Tenant == b.Tenant && a.Id == b.Id
        ? b with { Version = b.Version - a.Version } : throw new InvalidDataException("Changed key"))
        .Where(x => x.Version != 0).ToArray();
    return new(reply, changed);
}

static void Check(Observed actual, Run run)
{
    var c = run.Trial;
    var expected = new Reply(run.Status, run.Expected, run.Status == 200 ? $"{c.Tenant}/{c.Id}" : null);
    Row[] changes = run.Status == 200 && c.Action == "write" ? [new(c.Tenant, c.Id, 1)] : [];
    if (actual.Reply != expected || !actual.Changed.SequenceEqual(changes))
        throw new InvalidDataException($"IAM{run.Study} {c.Name} {run.Guard} expected {run.Expected}, observed {actual.Reply.Reason}");
}

static void Save(string path, string data, bool write)
{
    data = data.ReplaceLineEndings("\n");
    if (write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, data);
    }
    else if (File.ReadAllText(path).ReplaceLineEndings("\n") != data)
        throw new InvalidDataException("Evidence differs in " + path);
}

record Observed(Reply Reply, Row[] Changed);
record Observation(string Study, string Name, string Guard, Observed Api, Observed Worker);
