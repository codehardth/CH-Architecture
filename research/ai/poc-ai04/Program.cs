using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Drift;
using History;
using Permissions;

if (args is not (["--check"] or ["--write"])) return 2;
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true, AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
};
var inputs = JsonSerializer.Deserialize<Revision[]>(Console.In.ReadToEnd(), json)!;
var ledger = JsonSerializer.Deserialize<ExceptionGrant[]>(File.ReadAllText("approvals.json"), json)!;
Edge[] required = [
    new("MSBuild", "Shop.Core", "ProjectReference", "Shared.csproj"),
    new("Keycloak", "shop/reporter", "permission", "order.read")
];
var frames = inputs.Select(x =>
{
    var deps = x.Refs.Select(dep => new Fact(new("MSBuild", "Shop.Core", dep[0], dep[1]), "Shop.Core.csproj", true));
    var permissions = (x.Grants ?? []).Select(p => new Fact(new("Keycloak", "shop/reporter", "permission", p),
        x.Profile + "/permission", true));
    return new Frame(new("shop", x.Sha, [new("MSBuild", x.Complete), new("Keycloak", x.Grants != null)],
        deps.Concat(permissions).ToArray(), []), x.Parent, x.Day, x.Edited);
}).ToArray();
Step[] Run(Frame[] series) => Timeline.Trace(series, required, ledger);
var steps = Run(frames);
void Require(bool condition, string name)
{
    if (!condition) throw new InvalidDataException(name);
}
string[] expected = ["Pass", "Accepted", "Accepted", "Block", "Block", "Review", "Block", "Review",
    "Block", "Block", "Pass", "Block", "Pass"];
Require(steps.Select(x => x.Verdict).SequenceEqual(expected), "Unexpected timeline " +
    string.Join(",", steps.Select(x => x.Verdict)));
Require(steps[1].Risks.Count(r => r.Disposition == "Accepted") == 2 &&
    steps[2].Assessment.Difference.Verdict == "Stable", "Semantic order");
Require(steps[3].Assessment.Difference.Changes.Length == 0 &&
    steps[3].Risks.Single(x => x.Key.Source == "Keycloak").Disposition == "Expired", "Static expiry");
Require(steps[4].PolicyEdited && steps[4].Assessment.Excess.Length == 2 &&
    steps[4].Risks.Any(r => r.Disposition == "Expired"), "Candidate approval");
Require(steps[5].Risks.Count(r => r.State == "Unconfirmed") == 2 &&
    steps[6].Risks.Any(r => r.State == "Unconfirmed") && steps[6].Assessment.Excess.Length == 1, "Partial input");
Require(steps[7].Risks.All(r => r.State == "Resolved") &&
    steps[8].Risks.Count(r => r.State == "Reopened" && r.Episodes == 2 && r.FirstSeen == inputs[1].Sha) == 2,
    "Recurrence");
Require(steps[9].Risks.Any(r => r.Key.Target == "npgsql@10.0.4" && r.Disposition == "Unapproved") &&
    steps[10].Risks.All(r => r.State == "Resolved"), "Version identity");
Require(steps[11].PolicyEdited && steps[11].Assessment.Verdict == "Pass", "Policy mutation only");
Require(Run([frames[0], frames[1] with { Parent = "unrelated" }]).Length == 0, "Broken ancestry");
Require(Run([frames[0], frames[1] with { Day = 0 }]).Length == 0, "Clock regression");
Require(Run([frames[0], frames[1] with { Snapshot = frames[0].Snapshot }]).Length == 0, "Duplicate revision");
Require(JsonSerializer.Serialize(steps, json) == JsonSerializer.Serialize(Run(frames), json), "Replay");
var checks = Controls.Verify(frames, required, ledger);
var text = new StringBuilder("# AI04 · First-parent drift history\n\n[Method](../README.md) · [Risk history](evidence.json)\n\n");
text.AppendLine("| Day | Fixture revision | Scenario | Facts | Ledger edited | Current or uncertain risks | Verdict |");
text.AppendLine("|---:|---|---|---|---|---|---|");
foreach (var (x, s) in inputs.Zip(steps))
{
    var active = s.Risks.Where(r => r.State != "Resolved")
        .Select(r => $"{r.Key.Target} {r.State} ({r.Disposition})");
    text.AppendLine($"| {x.Day} | {x.Sha[..8]} | {x.Label} | {s.Assessment.Difference.Verdict} | " +
        $"{(x.Edited ? "yes" : "no")} | {string.Join(", ", active)} | {s.Verdict} |");
}
void Save(string path, string content)
{
    content = content.ReplaceLineEndings("\n");
    if (args[0] == "--write") File.WriteAllText(path, content);
    else Require(content == File.ReadAllText(path).ReplaceLineEndings("\n"), path);
}
Save("results/outcomes.md", text.ToString());
Save("results/evidence.json", JsonSerializer.Serialize(inputs.Zip(steps, (input, result) => new { input, result }), json) + "\n");
Console.WriteLine($"AI04 verified {steps.Length} Git revisions, three rejected histories, {checks} controls and deterministic replay.");
return 0;

record Revision(string Sha, string Parent, int Day, string Label, bool Edited, string[][] Refs, bool Complete,
    string Profile, string[]? Grants);
