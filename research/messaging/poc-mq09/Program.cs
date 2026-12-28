using System.Text;
using ArchitectureDrift;

if (args is not (["--replay"] or ["--check"] or ["--write"]))
    throw new ArgumentException("Use --replay, --check or --write from the MQ09 directory");

const string evidence = "results/evidence.json";
var samples = args[0] == "--replay"
    ? JsonWire.Read<Evidence>(File.ReadAllText(evidence)).Samples
    : await Lab.Capture();
var result = Study.Run(samples);
var rows = result.Outcomes;
var probes = result.Samples.Access.SelectMany(a => a.Probes).ToArray();
var summary = $"Verified {rows.Length} comparisons. Pass {Count("Pass")}, Block {Count("Block")}, Review {Count("Review")}.";
var report = new StringBuilder("""
    # POC-MQ09 · Measured drift

    [Experiment](../README.md) · [Captured inputs and exact deltas](evidence.json) · [Independent expectations](../Comparisons.cs)

    """);
report.AppendLine();
report.AppendLine(summary);
report.AppendLine($"The {samples.Traces.Length} Wolverine traces and {samples.Access.Length} access profiles are reused across comparisons.");
report.AppendLine($"RabbitMQ allowed {probes.Count(p => p.Allowed)} of {probes.Length} operations and refused {probes.Count(p => !p.Allowed)}.");
report.AppendLine();
report.AppendLine("MQ06 evaluates only the candidate traffic and bindings. MQ09 also checks permissions and coverage across both revisions.");
report.AppendLine("Unverified means a comparison lacked evidence on one side. A proven violation in the candidate still blocks.");
report.AppendLine();
report.AppendLine("| # | Change | MQ06 | MQ09 | Introduced | Persistent | Resolved | Unverified | Coverage or cycle |");
report.AppendLine("|---|---|---|---|---|---|---|---|---|");
var n = 0;
foreach (var row in rows)
{
    var d = row.Drift;
    report.AppendLine($"| {++n} | {row.Name} | {row.TopologyVerdict} | {d.Verdict} | {List(d.Introduced)} | {List(d.Persistent)} | {List(d.Resolved)} | {List(d.Unverified)} | {List(d.Gaps)} |");
}
report.AppendLine();
report.AppendLine("## Possible undeclared paths in the candidate");
report.AppendLine();
report.AppendLine("A permitted publish key, matching queue binding and permitted reader together support each path. Handler deliveries are recorded separately in the JSON traces.");
report.AppendLine();
report.AppendLine("| # | Publisher | Key | Queue | Reader |");
report.AppendLine("|---|---|---|---|---|");
for (var i = 0; i < rows.Length; i++)
    foreach (var f in rows[i].Possible)
        report.AppendLine($"| {i + 1} | {f.Owner} | {f.Key} | {f.Queue} | {f.Handler} |");
Compare(evidence, JsonWire.Write(result));
Compare("results/outcomes.md", report.ToString().ReplaceLineEndings("\n"));
Console.WriteLine(summary);

int Count(string verdict) => rows.Count(r => r.Drift.Verdict == verdict);

static string List(Issue[] issues) =>
    string.Join(" · ", issues.Select(i => $"`{Comparisons.Describe(i)}`").DefaultIfEmpty("—"));

void Compare(string file, string actual)
{
    if (args[0] == "--write")
    {
        Directory.CreateDirectory("results");
        File.WriteAllText(file, actual);
    }
    else if (File.ReadAllText(file).ReplaceLineEndings("\n") != actual)
        throw new InvalidOperationException($"Evidence differs from {file}");
}
