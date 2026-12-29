using System.Text;
using System.Text.Json;
using Grants;
using Probes;
using Realms;
using M = Matching;

if (args is not (["--live"] or ["--check"] or ["--write"])) return 2;
var offline = args[0] == "--check";
var write = args[0] == "--write";
var packet = Packet.Read();
var config = RealmReader.Read(packet.Config.GetRawText());
var issues = Assessment.Check(config);
if (issues.Length != 0) throw new InvalidDataException(string.Join(",", issues.Select(x => x.Code)));
var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText("fixtures/cases.json"), Packet.Json)!;
const string file = "results/evidence.json";
var saved = offline ? JsonSerializer.Deserialize<Receipt[]>(File.ReadAllText(file), Packet.Json)! : [];
if (cases.Length != 14 || cases.DistinctBy(x => x.Name).Count() != cases.Length ||
    !offline && packet.Tokens!.Count != cases.Length) throw new InvalidDataException("Wrong cohort");
var controls = await TokenControls.Run();
var records = new List<Receipt>();
var table = new StringBuilder("""
# IAM03 · Keycloak service accounts

[Method](../README.md) · [Recorded observations](evidence.json)

| Case | Intended | Validated permission | Nested roles | Finding |
|---|---|---|---|---|

""");
foreach (var c in cases)
{
    var id = "probe-" + c.Name;
    var client = new Key(TypeOfItem.Client, id);
    var app = config.Items.Single(x => x.Key == client);
    var mappers = config.Mappers.Where(x => x.Owner == client).ToArray();
    if (app.Enabled != true || app.FullScopeAllowed != false || config.Enabled != true ||
        config.Links.Any(l => l.From == client && l.Relation != Relation.RoleScope) ||
        mappers.Length != 2 || mappers.Count(x => x.Type == "oidc-usermodel-client-role-mapper" &&
            x.JsonType == "String" && x.Multivalued == true && string.IsNullOrEmpty(x.RolePrefix)) != 1 ||
        mappers.Count(x => x.Type == "oidc-audience-mapper") != 1)
        throw new InvalidDataException("Unsupported profile");
    var user = packet.Config.GetProperty("users").EnumerateArray()
        .Single(u => u.GetProperty("serviceAccountClientId").GetString() == id);
    var roles = user.GetProperty("realmRoles").EnumerateArray().Select(x => new Key(TypeOfItem.RealmRole, x.GetString()!))
        .Concat(user.GetProperty("clientRoles").EnumerateObject().SelectMany(p => p.Value.EnumerateArray()
            .Select(x => new Key(TypeOfItem.ClientRole, x.GetString()!, p.Name)))).Append(config.DefaultRole!).ToArray();
    if (roles.Any(role => !config.Items.Any(i => i.Key == role))) throw new InvalidDataException("Unknown role");
    var predicted = Projection.Predict(config, client, roles);
    var actual = offline ? saved.Single(x => x.Name == c.Name).Actual : await packet.Validate(id);
    if (JsonSerializer.Serialize(predicted) != JsonSerializer.Serialize(actual))
        throw new InvalidDataException("Projection mismatch in " + id);
    var finding = Projection.Finding(c.Intent, actual);
    if (finding != c.Finding) throw new InvalidDataException("Unexpected authorization in " + id);

    // Join only the flat permissions visible to the API. A matching claim by itself
    // cannot establish role provenance. The separate intent comparison checks that.
    M.Key Permission(string name) => new(M.Kind.ClientRole, config.Realm, "ch-orders", name);
    var match = M.Match.Join(new(id, id, true,
        [new("GET /api/orders", Permission("order.read"), M.Level.Pass, "Read"),
         new("POST /api/orders", Permission("order.write"), M.Level.Pass, "Write")],
        actual.Permissions.Select((p, i) => new M.Offer($"/permission/{i}", Permission(p), M.Level.Pass, "Token")).ToArray()));
    var accessible = match.Rows.Where(r => r.Level == M.Level.Pass).Select(r => r.At).ToArray();
    records.Add(new(c.Name, c.Intent, predicted, actual, accessible, finding));
    static string Show(string[] items) => items.Length == 0 ? "—" : string.Join(", ", items);
    table.AppendLine($"| {c.Name} | {Show(c.Intent)} | {Show(actual.Permissions)} | {Show(actual.Nested)} | {finding} |");
}
Packet.Save(file, JsonSerializer.Serialize(records, Packet.Json) + "\n", write);
Packet.Save("results/outcomes.md", table.ToString(), write);
Console.WriteLine($"Verified {records.Count} role projections ({args[0]}), {records.Count(x => x.Finding != "Aligned")} mapping controls " +
    $"and {controls} token controls.");
return 0;

record Case(string Name, string[] Intent, string Finding = "Aligned");
record Receipt(string Name, string[] Intent, Prediction Projected, Prediction Actual, string[] Accessible, string Finding);
