using System.Text;
using System.Text.Json;
using Drift;
using Permissions;
using Probes;
using Grants;

if (args is not (["--write"] or ["--live"] or ["--check"])) return 2;
bool write = args[0] == "--write";
const string path = "results/grants.json";
var packet = args[0] == "--check" ? null : Packet.Read();
var saved = packet == null ? JsonSerializer.Deserialize<Profile[]>(File.ReadAllText(path), Packet.Json)! : [];
(string Name, string Expected)[] controls = [
    ("empty",""), ("read","r"), ("write","w"), ("both","rw"), ("editor","rw"), ("supervisor","rw"),
    ("narrow","r"), ("composite-scope","w"), ("realm-only",""), ("billing-only",""), ("nested",""),
    ("disabled",""), ("wrong-source","r"), ("wrong-audience","!"), ("group","rw"), ("constant","w")
];
if (packet != null && packet.Tokens!.Count != controls.Length) throw new InvalidDataException("Cohort");
var captures = new List<Profile>();
foreach (var (name, expected) in controls)
{
    var actual = packet == null ? saved.Single(x => x.Name == name).Grants : await packet.Validate("probe-" + name);
    string[] permissions = [.. new[] { "order.read", "order.write" }.Where(p => expected.Contains(p == "order.read" ? "r" : "w"))];
    if (actual.Accepted != (expected != "!") || !actual.Permissions.SequenceEqual(permissions) ||
        !actual.Nested.SequenceEqual(name == "nested" ? new[] { "order.read" } : Array.Empty<string>()))
        throw new InvalidDataException("Unexpected grants for " + name);
    captures.Add(new(name, actual));
}
const string dataset = "ch-disc03/ch-orders";
const string source = "Keycloak";
Edge Key(string permission) => new(source, "shop/reporter", "permission", permission);
var read = Key("order.read");
var writeKey = Key("order.write");
var permit = new ExceptionGrant(dataset, writeKey, 20270301, 20270331, "orders", "Quarter close");
Snapshot Capture(string name, string revision)
{
    if (name == "unavailable") return new(dataset, revision, [new(source, false)], [], ["NoToken"]);
    var profile = captures.Single(x => x.Name == name);
    return new(dataset, revision, [new(source, true)], profile.Grants.Permissions.Select(p =>
        new Fact(Key(p), name + "/permission", true)).ToArray(), profile.Grants.Accepted ? [] : ["WrongAudience"]);
}
var rows = new List<object>();
var table = new StringBuilder("# IAM09 · Effective permission changes\n\n[Method](../README.md) · [Validated grants](grants.json) · [Decisions](evidence.json)\n\n");
table.AppendLine("| Change | From | To | Added | Removed | Excess | Missing | Verdict |");
table.AppendLine("|---|---|---|---:|---:|---:|---:|---|");
void Test(string reason, string from, string to, string expected, int added, int removed, int excess, int missing,
    ExceptionGrant? approval = null, int day = 20270331)
{
    var result = Audit.Evaluate(Capture(from, "before"), Capture(to, "after"), [read],
        approval == null ? [] : [approval], day);
    var delta = result.Difference;
    if (result.Verdict != expected || result.Excess.Length != excess || result.Missing.Length != missing ||
        delta.Changes.Count(x => x.Kind == "Added") != added || delta.Changes.Count(x => x.Kind == "Removed") != removed ||
        result.Accepted.Length != (expected == "Accepted" ? 1 : 0))
        throw new InvalidDataException(reason + " " + result.Verdict);
    rows.Add(new { reason, from, to, day, approval, result });
    table.AppendLine($"| {reason} | {from} | {to} | {added} | {removed} | {excess} | {missing} | {result.Verdict} |");
}
Test("Direct grant", "read", "both", "Block", 1,0,1,0);
Test("Client composite", "read", "editor", "Block", 1,0,1,0);
Test("Realm composite", "read", "supervisor", "Block", 1,0,1,0);
Test("Group membership", "read", "group", "Block", 1,0,1,0);
Test("Scope widened", "narrow", "editor", "Block", 1,0,1,0);
Test("Constant mapper", "read", "constant", "Block", 1,1,1,1);
Test("Mapper disabled", "write", "disabled", "Review", 0,1,0,1);
Test("Nested grant restored", "nested", "read", "Pass", 1,0,0,0);
Test("Same-name billing role", "read", "billing-only", "Review", 0,1,0,1);
Test("Excess persists", "both", "group", "Block", 0,0,1,0);
Test("Excess revoked", "group", "read", "Pass", 0,1,0,0);
Test("Same grants", "read", "narrow", "Pass", 0,0,0,0);
Test("Wrong audience", "read", "wrong-audience", "Review", 0,1,0,1);
Test("No token evidence", "both", "unavailable", "Review", 0,0,0,0);
Test("Unknown baseline", "unavailable", "both", "Block", 0,0,1,0);
Test("Inclusive approval", "read", "group", "Accepted", 1,0,0,0,permit);
Test("Expired without a diff", "both", "both", "Block", 0,0,1,0,permit,20270401);
Test("Future approval", "read", "both", "Block", 1,0,1,0,permit,20270228);
Test("Other audience", "read", "both", "Block", 1,0,1,0,permit with { Dataset = "ch-disc03/ch-billing" });
Test("Other principal", "read", "both", "Block", 1,0,1,0,permit with { Key = writeKey with { Subject = "shop/worker" } });
Test("No approver", "read", "both", "CheckFailed", 1,0,0,0,permit with { Owner = "" });
var checks = Controls.Verify(Capture("read", "before"), Capture("both", "after"), read, permit);
Packet.Save(path, JsonSerializer.Serialize(captures, Packet.Json) + "\n", write);
Packet.Save("results/evidence.json", JsonSerializer.Serialize(rows, Packet.Json) + "\n", write);
Packet.Save("results/outcomes.md", table.ToString(), write);
Console.WriteLine($"IAM09 verified {captures.Count} profiles and {rows.Count} transitions with {checks} controls ({args[0]}).");

return 0;
record Profile(string Name, Prediction Grants);
