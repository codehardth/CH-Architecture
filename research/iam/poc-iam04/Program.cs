using System.Text;
using System.Text.Json;
using Probes;
using Orders;
using Grants;
using Parity;

if (args is not (["--live"] or ["--check"] or ["--write"])) return 2;
var packet = Packet.Read();
var offline = args[0] == "--check";
var write = args[0] == "--write";
const string file = "results/evidence.jsonl";
var json = new JsonSerializerOptions(Packet.Json) { WriteIndented = false };
var accounts = JsonSerializer.Deserialize<Account[]>(File.ReadAllText("../poc-iam03/results/evidence.json"), json)!
    .Append(new("absent", [], new(false, [], []))).ToArray();
var saved = offline ? File.ReadAllLines(file).Select(s => JsonSerializer.Deserialize<Trial>(s, json)!).ToArray() : [];
var trials = new List<Trial>();
var report = new StringBuilder("""
# IAM04 · Two entry points per operation

[Method](../README.md) · [Per-call observations](evidence.jsonl)

| API | Worker | Operation | Pairs | API calls | Worker calls | Policy differences from claim rule | Mapping differences from intent |
|---|---|---|---:|---:|---:|---|---:|

""");
void Require(bool check, string code)
{
    if (!check) throw new InvalidDataException(code);
}
Require(accounts.Length == 15 && accounts.Select(c => c.Name).Distinct().Count() == 15, "Cohort");
Require(Compare.Inspect(true, false, false, new(403, 1), new(403, 0)).Policy == "InvalidEvidence", "Denied effect");
Require(Compare.Inspect(true, true, true, new(204, 1), new(204, 2)).Policy == "InvalidEvidence", "Duplicate");
Require(Compare.Inspect(false, false, false, new(401, 0), new(204, 1)).Policy == "InvalidEvidence", "Anonymous");
Require(Compare.Inspect(false, true, true, new(401, 0), new(401, 0)).Policy == "InvalidEvidence", "Grant without identity");
Require(Compare.Inspect(true, false, false, new(401, 0), new(403, 0)).Policy == "InvalidEvidence", "Rejected identity");
Require(Compare.Inspect(false, false, false, new(401, 0), new(403, 0)).Policy == "InvalidEvidence", "Forbidden stranger");
Require(Compare.Inspect(true, true, true, new(403, 0), new(204, 1)).Policy == "ApiStricter", "API stricter");
Require(Compare.Inspect(true, true, true, new(403, 0), new(403, 0)).Policy == "BothStricter", "Both stricter");
await using var app = offline ? null : await EntryPoints.Start(packet);
if (app != null)
    await app.Controls(await packet.Validate("probe-both"), await packet.Validate("probe-read"));

(string Api, string Worker, string Drift)[] profiles = [
    ("Required", "Required", "Aligned"),
    ("Required", "Login", "WorkerWeaker"),
    ("Login", "Required", "ApiWeaker"),
    ("Login", "Login", "BothWeaker"),
    ("Required", "Both", "WorkerStricter")
];
foreach (var profile in profiles)
foreach (var operation in new[] { "order.read", "order.write" })
{
    var group = new List<Trial>();
    foreach (var c in accounts)
    {
        var id = "probe-" + c.Name;
        Receipt api, worker;
        if (app == null)
        {
            var prior = saved.Single(x => x.Name == c.Name && x.Operation == operation &&
                x.HttpPolicy == profile.Api && x.WorkerPolicy == profile.Worker);
            (api, worker) = (prior.Api, prior.Worker);
        }
        else
        {
            var token = c.Name == "absent" ? null : packet.Tokens![id];
            var principal = token == null ? new Prediction(false, [], []) : await packet.Validate(id);
            Require(JsonSerializer.Serialize(principal) == JsonSerializer.Serialize(c.Actual), "Changed identity");
            api = await app.Api(token, operation, profile.Api);
            worker = await app.Worker(principal, operation, profile.Worker);
        }
        var granted = c.Actual.Permissions.Contains(operation);
        var result = Compare.Inspect(c.Actual.Accepted, granted, c.Intent.Contains(operation), api, worker);
        var expected = profile.Worker == "Both" ? granted && c.Actual.Permissions.Length == 1 :
            c.Actual.Accepted && !granted;
        Require(result.Policy == (expected ? profile.Drift : "Aligned"), "Unexpected result for " + c.Name);
        group.Add(new(c.Name, operation, profile.Api, profile.Worker, api, worker, result));
    }
    var drift = group.Count(x => x.Result.Policy != "Aligned");
    var mapping = group.Count(x => x.Result.Mapping != "Aligned");
    Require(mapping == (operation == "order.read" ? 2 : 1), "Grant differences");
    var difference = drift == 0 ? "0" : $"{drift} {profile.Drift}";
    report.AppendLine($"| {profile.Api} | {profile.Worker} | {operation} | {group.Count} | " +
        $"{group.Sum(x => x.Api.Calls)} | {group.Sum(x => x.Worker.Calls)} | {difference} | {mapping} |");
    trials.AddRange(group);
}
Require(trials.Count == 150 && trials.Count(t => t.Result.Policy == "WorkerWeaker") == 15 &&
    trials.Count(t => t.Result.Policy == "BothWeaker") == 15 &&
    trials.Count(t => t.Result.Policy == "ApiWeaker") == 15 &&
    trials.Count(t => t.Result.Policy == "WorkerStricter") == 5, "Control counts");
Packet.Save(file, string.Concat(trials.Select(t => JsonSerializer.Serialize(t, json) + "\n")), write);
Packet.Save("results/outcomes.md", report.ToString(), write);
Console.WriteLine($"Verified {trials.Count} pairs ({args[0]}). Guarded routes still carry three mapping differences.");
return 0;

record Account(string Name, string[] Intent, Prediction Actual);
record Trial(string Name, string Operation, string HttpPolicy, string WorkerPolicy, Receipt Api, Receipt Worker, Decision Result);
