using System.Text.Json;
using System.Text;
using Lab;
using Policy;

if (args is ["--openiddict"])
{
    var issuer = await SecondProvider.Issue();
    var samples = Scenarios.All();
    await using var service = await Runtime.Start([issuer], samples);
    foreach (var sample in samples)
    {
        var receipt = await service.Request(issuer.Name, issuer.Tokens[sample.Caller], "approve", sample.Name);
        if (receipt.Reason != sample.Reason ||
            Access.Evaluate(sample.Expected, receipt.Status, receipt.Challenge, receipt.Calls) != "Aligned")
            throw new InvalidDataException(sample.Name + " " + receipt.Status + " " + receipt.Reason);
    }
    Console.WriteLine($"OpenIddict verified {samples.Length} ABAC requests.");
    return 0;
}
if (args is not (["--check"] or ["--live"] or ["--write"])) return 2;
var offline = args[0] == "--check";
var write = args[0] == "--write";
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true, WriteIndented = true
};
string PathOf(string study, string file) => $"../poc-iam{study}/results/{file}";
void Require(bool condition, string label)
{
    if (!condition) throw new InvalidDataException(label);
}
void Save(string study, string file, string text)
{
    text = text.ReplaceLineEndings("\n");
    var path = PathOf(study, file);
    if (write) File.WriteAllText(path, text);
    else Require(File.ReadAllText(path).ReplaceLineEndings("\n") == text, "Changed " + path);
}
T Read<T>(string study, string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(PathOf(study, file)), json)!;
void EvidenceFor<T>(string study, T value) => Save(study, "evidence.json", JsonSerializer.Serialize(value, json) + "\n");
StringBuilder Report(string id, string title, string header) => new StringBuilder()
    .AppendLine($"# IAM{id} · {title}").AppendLine().AppendLine("[Method](../README.md) · [Evidence](evidence.json)")
    .AppendLine().AppendLine(header).AppendLine("|" + string.Concat(Enumerable.Repeat("---|", header.Count(c => c == '|') - 1)));

Console.WriteLine($"Policy lab verified {Controls.Rules()} rule controls and {await Controls.Tokens()} token controls.");

var packet = offline ? null : JsonSerializer.Deserialize<Packet>(Console.In.ReadToEnd(), json)!;
// Persist only the small registration allowlist, never protocol mapper values or credentials.
string[] exported = ["clientId", "enabled", "publicClient", "standardFlowEnabled", "serviceAccountsEnabled",
    "implicitFlowEnabled", "directAccessGrantsEnabled", "clientAuthenticatorType", "attributes", "redirectUris"];
var apps = packet == null ? Read<JsonElement[]>("08", "registrations.json") :
    packet.Clients.Select(x => JsonSerializer.SerializeToElement(x.EnumerateObject()
        .Where(p => exported.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Name == "attributes"
            ? JsonSerializer.SerializeToElement(p.Value.EnumerateObject().Where(a => Inspect.Attributes.Contains(a.Name))
                .ToDictionary(a => a.Name, a => a.Value)) : p.Value))).ToArray();
var registrations = Inspect.Run(apps);
Save("08", "registrations.json", JsonSerializer.Serialize(apps, json) + "\n");
Require(registrations.Length == 26 && registrations.Count(x => x.Finding.Verdict == "Block") == 12 &&
    registrations.Count(x => x.Finding.Verdict == "Review") == 3, "Registration counts");
var config = Report("08", "Client configuration", "| Registration or variant | Profile | Verdict | Findings |");
foreach (var r in registrations)
    config.AppendLine($"| {r.Case} | {r.Finding.Type} | {r.Finding.Verdict} | {string.Join(", ", r.Finding.Reasons)} |");
EvidenceFor("08", registrations);
Save("08", "outcomes.md", config.ToString());
Console.WriteLine("IAM08 verified 10 registrations and 16 controlled variants.");

var first = packet == null ? null : new Provider("Keycloak", packet.Issuer, packet.Jwks, packet.Tokens);
var second = offline ? null : await SecondProvider.Issue();
var cases = Scenarios.All();
await using var api = offline ? null : await Runtime.Start([first!, second!], cases);
string? Token(Provider provider, string name) => name == "absent" ? null : provider.Tokens[name];

var actions = new List<Probe>();
foreach (var name in Known.All.Append("absent"))
foreach (var op in new[] { "read", "write" })
{
    var expected = name is "other" or "absent" ? 401 :
        op == "read" && name is ("reader" or "portal") || op == "write" && name == "writer" ? 200 : 403;
    actions.Add(new(name, op, expected));
}
actions.Add(new("reader", "login", 403));
actions.Add(new("signed", "login", 403));
var saved = offline ? Read<Observation[]>("10", "evidence.json") : [];
var observed = new List<Observation>();
var http = Report("10", "Live token decisions", "| Caller | Route | Contract | HTTP | Calls | Finding |");
foreach (var p in actions)
{
    var reply = api == null ? saved.Single(x => x.Input == p).Reply :
        await api.Request("Keycloak", Token(first!, p.Actor), p.Action);
    var finding = Access.Evaluate(p.Expected, reply.Status, reply.Challenge, reply.Calls);
    var reason = p.Action == "login" || p.Expected == 200 ? "Allow" :
        p.Expected == 401 ? "Challenge" : "Permission";
    Require(finding == (p.Action == "login" ? "Excess" : "Aligned") && reply.Reason == reason,
        $"HTTP {p.Actor}/{p.Action} expected {p.Expected}, observed {reply.Status} {reply.Reason}");
    observed.Add(new(p, reply, finding));
    http.AppendLine($"| {p.Actor} | {p.Action} | {p.Expected} | {reply.Status} | {reply.Calls} | {finding} |");
}
Require(Access.Evaluate(401, 401, false, 0) == "InvalidEvidence" &&
    Access.Evaluate(403, 403, false, 1) == "InvalidEvidence" &&
    Access.Evaluate(200, 200, false, 2) == "InvalidEvidence", "Receipt controls");
EvidenceFor("10", observed);
Save("10", "outcomes.md", http.ToString());
Console.WriteLine($"IAM10 verified {observed.Count} requests and three receipt controls.");

var prior = offline ? Read<Abac[]>("11", "evidence.json") : [];
var outcomes = new List<Abac>();
var abac = Report("11", "Invoice approval", "| Scenario | Caller | HTTP | Reason | Calls |");
foreach (var test in cases)
{
    var reply = api == null ? prior.Single(r => r.Input.Name == test.Name).Reply :
        await api.Request("Keycloak", first!.Tokens[test.Caller], "approve", test.Name);
    var actor = new Actor(test.Caller, test.Caller == "south" ? "south" : "north",
        test.Caller == "missing" ? null : "shipping", test.Caller == "invalid" ? null : 10000);
    var predicted = test.Caller == "writer" ? "Permission" : Approval.Decide(actor, test.Resource, test.Environment);
    Require(predicted == test.Reason && reply.Reason == test.Reason &&
        Access.Evaluate(test.Expected, reply.Status, reply.Challenge, reply.Calls) == "Aligned",
        $"ABAC {test.Name} expected {test.Reason}, observed {reply.Reason}");
    outcomes.Add(new(test, reply));
    abac.AppendLine($"| {test.Name} | {test.Caller} | {reply.Status} | {reply.Reason} | {reply.Calls} |");
}
EvidenceFor("11", outcomes);
Save("11", "outcomes.md", abac.ToString());
Console.WriteLine($"IAM11 verified {outcomes.Count} ABAC decisions.");

Require(Parity.Compare(403, 200, 200, true, true) == "BaselineMismatch" &&
    Parity.Compare(200, 200, 200, false, true) == "UnsupportedDecision" &&
    Parity.Compare(200, 200, 403, true, false) == "Diverged", "Parity controls");
var pairs = new List<Pair>();
var history = offline ? Read<Pair[]>("12", "evidence.json") : [];
var comparisons = Report("12", "Provider equivalence", "| Case | Keycloak | OpenIddict | Result |");
async Task PairWith(string label, string name, string action, int expected, Receipt baseline,
    string scenario = "ordinary", string intended = "Equivalent")
{
    var other = api == null ? history.Single(p => p.Label == label).Other :
        await api.Request("OpenIddict", Token(second!, name), action, scenario);
    var result = Parity.Compare(expected, baseline.Status, other.Status, name != "partial", baseline == other);
    Require(Access.Evaluate(expected, other.Status, other.Challenge, other.Calls) != "InvalidEvidence" &&
        result == intended &&
        (result != "Review" || other.Reason == "MissingSubject") &&
        (result != "Excess" || other.Reason == "Allow"),
        $"Parity {label} observed {other.Status} {other.Reason}, {result}");
    pairs.Add(new(label, baseline, other, result));
    comparisons.AppendLine($"| {label} | {baseline.Status} {baseline.Reason} | {other.Status} {other.Reason} | {result} |");
}
foreach (var x in observed.Where(x => x.Input.Action != "login" && x.Input.Actor != "portal"))
    await PairWith(x.Input.Actor + "/" + x.Input.Action, x.Input.Actor, x.Input.Action, x.Input.Expected, x.Reply);
foreach (var x in outcomes)
    await PairWith("approve/" + x.Input.Name, x.Input.Caller, "approve", x.Input.Expected, x.Reply, x.Input.Name);
await PairWith("unsupported department", "partial", "approve", 200, outcomes[0].Reply, "exact-limit", "Review");
await PairWith("extra write scope", "broader", "write", 403,
    observed.Single(x => x.Input.Actor == "reader" && x.Input.Action == "write").Reply, intended: "Excess");
if (api != null)
{
    foreach (var (target, source) in new[] { (first!, second!), (second!, first!) })
    {
        var result = await api.Request(target.Name, source.Tokens["reader"], "read");
        Require(result == new Receipt(401, true, 0, "Challenge"), "Unexpected foreign issuer");
    }
    Console.WriteLine("IAM12 rejected both cross-issuer requests.");
}
EvidenceFor("12", pairs);
Save("12", "outcomes.md", comparisons.ToString());
Console.WriteLine($"IAM12 verified {pairs.Count} pairs ({args[0]}).");
return 0;

record Observation(Probe Input, Receipt Reply, string Finding);
record Abac(Case Input, Receipt Reply);
record Pair(string Label, Receipt Baseline, Receipt Other, string Result);
