using Discovery;
using Drift;
using System.Text;
using System.Text.Json;

if (args is ["--compare"])
{
    try
    {
        var pair = Wire.Read<Graph[]>(Console.In.ReadToEnd());
        if (pair.Length != 2 || pair.Any(x => x == null)) throw new InvalidDataException();
        var result = Graphs.Compare(pair[0], pair[1]);
        Console.Write(Wire.Write(new { result.Verdict, changes = result.Changes.Length, issues = result.Issues.Length }));
        return result.Verdict switch { "Stable" => 0, "Changed" => 1, "Review" => 3, _ => 2 };
    }
    catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException or ArgumentException)
    {
        Console.WriteLine("""{"verdict":"CheckFailed"}""");
        return 2;
    }
}
if (args is not (["--write"] or ["--check"])) return 2;
var g = Wire.Read<Graph>(File.ReadAllText("../poc-disc01/results/graph.json"));
var grant = g.Facts.Single(f => f.Relation == Relation.Assigned);
var write = g.Facts.Single(f => f.Relation == Relation.UsesPolicy && f.Target?.Name == "order.write");
var binding = g.Facts.Single(f => f.Relation == Relation.BoundTo);
var extra = grant with { Target = grant.Target! with { Name = "order.write" },
    Origin = grant.Origin with { Locator = "/users/0/clientRoles/orders-api/1" } };
Graph Drop(Discovery.Fact fact) => g with { Facts = g.Facts.Where(x => x != fact).ToArray() };
Graph Partial(Graph graph, Provider provider) => graph with
{
    Sources = graph.Sources.Select(s => s.Provider == provider ? s with { Coverage = Coverage.Partial } : s).ToArray()
};
var results = new List<object>();
var md = new StringBuilder("# DISC08 · Changes against DISC01\n\n[Method](../README.md) · [Traces](evidence.json)\n\n");
md.AppendLine("| Comparison | Verdict | Added | Removed | Uncertain or confirmed |");
md.AppendLine("|---|---|---:|---:|---:|");
void Test(string label, Graph b, string verdict, int add = 0, int remove = 0, int other = 0, Graph? baseline = null)
{
    var a = baseline ?? g;
    var delta = Graphs.Compare(a, b);
    var permuted = Graphs.Compare(a with { Facts = a.Facts.Reverse().ToArray() },
        b with { Facts = b.Facts.Reverse().ToArray(), Sources = b.Sources.Reverse().ToArray() });
    if (Wire.Write(delta) != Wire.Write(permuted) || verdict != delta.Verdict ||
        delta.Changes.Count(c => c.Kind == "Added") != add || delta.Changes.Count(c => c.Kind == "Removed") != remove ||
        delta.Changes.Length != add + remove + other)
        throw new InvalidDataException(label + " " + delta.Verdict + " " + delta.Changes.Length + " " + string.Join(",", delta.Issues));
    results.Add(new { label, delta });
    md.AppendLine($"| {label} | {verdict} | {add} | {remove} | {other} |");
}
Test("Identical", g, "Stable");
Test("Shuffled facts and sources", g with { Facts = g.Facts.Reverse().ToArray(), Sources = g.Sources.Reverse().ToArray() }, "Stable");
Test("Moved source lines", g with { Facts = g.Facts.Select(f => f.Origin.Provider == Provider.AspNetCore
    ? f with { Origin = f.Origin with { Locator = "L100" } } : f).ToArray() }, "Stable");
Test("Repeated observation", g with { Facts = [.. g.Facts, grant] }, "Stable");
Test("New assignment", g with { Facts = [.. g.Facts, extra] }, "Changed", 1);
Test("Scoped role moved", Drop(grant) with { Facts = [.. Drop(grant).Facts,
    grant with { Target = grant.Target! with { Scope = "shop/reports-api" } }] }, "Changed", 1, 1);
Test("Dropped write permission", Drop(write), "Changed", remove: 1);
Test("Unbound queue", Drop(binding), "Changed", remove: 1);
Test("Partial queue export", Partial(Drop(binding), Provider.RabbitMq), "Review", other: 1);
Test("Blind baseline", g, "Review", other: 1, baseline: Partial(Drop(grant), Provider.Keycloak));
Test("Partial plus proven change", Partial(Drop(write), Provider.Keycloak), "Review", remove: 1);
var inferred = g with { Facts = g.Facts.Select(f => f == grant
    ? f with { Origin = f.Origin with { Confidence = Confidence.Inferred } } : f).ToArray() };
Test("Claim became inferred", inferred, "Review", other: 1);
Test("Claim confirmed", g, "Review", other: 1, baseline: inferred);
Test("Inferred only on both", inferred, "Review", other: 1, baseline: inferred);
Test("Missing provider", g with { Sources = g.Sources.Where(s => s.Provider != Provider.Keycloak).ToArray(),
    Facts = g.Facts.Where(f => f.Origin.Provider != Provider.Keycloak).ToArray() }, "Review",
    other: g.Facts.Count(f => f.Origin.Provider == Provider.Keycloak));
Test("Candidate drops required source", g with { Expected = g.Expected.Skip(1).ToArray() }, "CheckFailed");
Test("Conflicting coverage reports", g with { Sources = [.. g.Sources, g.Sources[0]] }, "CheckFailed");
Test("Other dataset", g with { Dataset = "other" }, "CheckFailed");
Test("Unsupported schema", g with { Schema = "unknown" }, "CheckFailed");
var checks = Controls.Verify(g);
void Save(string path, string content)
{
    content = content.ReplaceLineEndings("\n");
    if (args[0] == "--write") File.WriteAllText(path, content);
    else if (content != File.ReadAllText(path).ReplaceLineEndings("\n")) throw new InvalidDataException(path);
}
Save("results/evidence.json", Wire.Write(results));
Save("results/outcomes.md", md.ToString());
Console.WriteLine($"DISC08 verified {results.Count} comparisons over {g.Facts.Length} facts and their permutations, and {checks} controls.");
return 0;
