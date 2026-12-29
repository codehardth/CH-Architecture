using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Architecture.Discovery;
using Architecture.Policy;
using Architecture.Reader;
using YamlDotNet.Core;

namespace ChArch;

internal sealed record Candidate(string Type, string Classification, int Score, string RootStatus, string[] Owners,
    bool Configured, bool Selectable, string? Review, string[] Reasons, Fact[] Evidence);
internal sealed record Relation(string Owner, string Field, string Child, string Status, string[] Reasons, Fact[] Evidence);
// Evidence comes from the analyzed project only. A direct reference can supply marker types, never candidates.
internal sealed record Scope(string[] Analyzed, string[] NotAnalyzed);
internal sealed record DiscoveryReport(string Project, string Assembly, Scope Scope, string? Policy, Resolution[] Markers,
    Candidate[] Entities, Relation[] Ownership, Proposal? Proposal)
{
    public string Schema => "ch.architecture/discovery/1";
    public string Operation => "discover";
    public int Exit => 0;
}

internal static class DiscoveryCommand
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static async Task<int> Run(string[] args)
    {
        var format = "text";
        try
        {
            string? project = null, path = null, approve = null;
            var selected = new SortedSet<string>(StringComparer.Ordinal);
            var formatted = false;
            var usage = new Problem("CLI001", "Use discover --project App.csproj [--policy architecture.yaml] " +
                "[--entity Namespace.Type ...] [--approve <preview-sha256>] [--format text|json|html].");
            for (var i = 1; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith('-')) throw usage;
                var value = args[i + 1];
                switch (args[i])
                {
                    case "--project" when project == null: project = value; break;
                    case "--policy" when path == null: path = value; break;
                    case "--entity" when selected.Add(value): break;
                    case "--approve" when approve == null: approve = value; break;
                    case "--format" when !formatted && value is "text" or "json" or "html":
                        format = value; formatted = true; break;
                    default: throw usage;
                }
            }
            if (project == null || approve != null && selected.Count == 0) throw usage;
            Configuration.Project(project);
            if (path == null && File.Exists(Configuration.FileName)) path = Configuration.FileName;
            Node? root = null;
            Policy? policy = null;
            byte[] bytes = [];
            if (path != null)
            {
                (root, bytes) = Configuration.Document(path);
                policy = Configuration.Core(root, path);
                if (policy.Project != project) throw new Problem("DISC002", "The policy must name the selected project.");
            }
            else if (selected.Count > 0) throw new Problem("DISC002", "Initialize an fcis-core policy before selecting entities.");
            var (inventory, references) = await Build(project, root == null ? [] : DiscoveryPolicy.Markers(root));
            var report = Review(project, path, root, policy, bytes, [.. selected], inventory, references, approve);
            var json = JsonSerializer.Serialize(report, Json);
            if (format == "json") Console.WriteLine(json);
            else if (format == "html") DiscoveryHtml.Write(Console.Out, report, json);
            else Print(report);
            return 0;
        }
        catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException or SpecError or YamlException
            or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or System.ComponentModel.Win32Exception)
        {
            var code = e switch { Problem p => p.Code, SpecError s => s.Code, _ => "DISC001" };
            var message = e is SpecError error ? $"{error.Path} line {error.At.Line} · {error.Message}" : e.Message;
            if (format == "json") Console.WriteLine(JsonSerializer.Serialize(new { operation = "discover", exit = 2, code, message }));
            else Console.Error.WriteLine($"{code} {message}");
            return 2;
        }
    }

    internal static DiscoveryReport Review(string project, string? path, Node? root, Policy? policy,
        byte[] bytes, string[] selected, Inventory inventory, string[] references, string? approve)
    {
        var (relations, candidates) = Rank(inventory, policy);
        Proposal? proposal = null;
        if (selected.Length != 0)
        {
            foreach (var name in selected)
                if (!candidates.Any(c => c.Type == name && c.Selectable))
                    throw new Problem("DISC002", $"Cannot select {name}. Resolve marker and ownership issues and choose a new entity candidate.");
            proposal = DiscoveryPolicy.Preview(path!, bytes, root!, policy!, [.. selected], inventory, approve);
        }
        return new DiscoveryReport(project, inventory.Assembly, new Scope([project], references), path, inventory.Markers, candidates, relations, proposal);
    }

    private static Relation[] Relations(string assembly, Edge[] edges, Dictionary<string, EntitySignals> signals)
    {
        // Only owners can participate in a cycle. Keep self-edges in the graph.
        var outgoing = edges.ToLookup(e => e.Owner);
        var index = outgoing.Select((g, i) => (g.Key, i)).ToDictionary(p => p.Key, p => p.i);
        var graph = outgoing.Select(g => g.Where(e => index.ContainsKey(e.Child))
            .Select(e => index[e.Child]).ToImmutableArray()).ToImmutableArray();
        var cycles = Engine.FindCycleGroups(graph).SelectMany((group, id) => group.Select(i => (i, id)))
            .ToDictionary(p => p.i, p => p.id);
        var counts = edges.CountBy(e => e.Child).ToDictionary();
        return [.. edges.Select(e =>
        {
            var evidence = e.Evidence;
            var cycle = index.TryGetValue(e.Child, out var child) && cycles.TryGetValue(child, out var group) &&
                cycles.TryGetValue(index[e.Owner], out var ownerGroup) && group == ownerGroup;
            var conflict = signals.TryGetValue(e.Child, out var s) && Engine.OwnershipConflict(s);
            if (cycle) evidence = [.. evidence, new("ownership-cycle", e.Child, evidence[0].Site)];
            if (conflict) evidence = [.. evidence, new("ownership-conflict", e.Child, evidence[0].Site)];
            var candidate = e.Fresh && counts[e.Child] == 1 && !cycle && !conflict;
            return new Relation(e.Owner, e.Field, e.Child, candidate ? "ChildCandidate" : "Unresolved", candidate ? []
                : [.. Engine.ExplainOwnership([.. evidence.Select(f => f.Kind)], 
                    e.Child.Contains("::") && !e.Child.StartsWith(assembly + "::", StringComparison.Ordinal),
                    signals.ContainsKey(e.Child), counts[e.Child] > 1)], evidence);
        })];
    }

    private static (Relation[], Candidate[]) Rank(Inventory inventory, Policy? policy)
    {
        var owners = inventory.Edges.ToLookup(e => e.Child, e => e.Owner);
        // A type that holds itself is a cycle, which stays unresolved. It is no second owner.
        int Others(string type) => owners[type].Where(o => o != type).Distinct().Count();
        var signals = inventory.Types.ToDictionary(t => t.Type, t =>
        {
            var kinds = t.Evidence.Select(f => f.Kind).ToHashSet();
            return new EntitySignals(kinds.Contains("identity"), kinds.Contains("entity-marker"),
                kinds.Contains("transition"), kinds.Contains("mapping"), kinds.Contains("value-marker"),
                kinds.Contains("declared"), kinds.Contains("convention"), kinds.Contains("contract"),
                kinds.Contains("repository"), kinds.Contains("save"),
                false, Others(t.Type), false);
        });
        var edges = Relations(inventory.Assembly, inventory.Edges, signals);
        var incoming = edges.ToLookup(e => e.Child);
        var outgoing = edges.ToLookup(e => e.Owner);
        var resolved = inventory.Markers.All(m => m.Status == "resolved");
        var candidates = inventory.Types.Select(t =>
        {
            var unresolved = incoming[t.Type].Concat(outgoing[t.Type]).Where(e => e.Status == "Unresolved")
                .Select(e => e.Owner + "." + e.Field).Distinct().ToImmutableArray();
            var signal = signals[t.Type] with
            {
                Owns = outgoing[t.Type].Any(e => e.Status == "ChildCandidate"),
                UnresolvedOwnership = !unresolved.IsEmpty,
                UnresolvedOwner = incoming[t.Type].Any(e => e.Status == "Unresolved" && e.Owner != t.Type)
            };
            var result = Engine.RankEntity(signal);
            var configured = policy?.ReviewEntities.Any(e => e.Name == t.Type) == true;
            var selectable = resolved && !configured && result.Classification == "EntityCandidate" &&
                Regex.IsMatch(t.Type, @"\A[A-Za-z_][A-Za-z_0-9]*(?:\.[A-Za-z_][A-Za-z_0-9]*)*\z");
            return new Candidate(t.Type, result.Classification, result.Score, result.RootStatus,
                owners[t.Type].Distinct().Order(StringComparer.Ordinal).ToArray(),
                configured, selectable, Engine.ExplainReview(signal), [.. Engine.ExplainRoot(signal, unresolved)], t.Evidence);
        }).OrderByDescending(c => c.Score).ThenBy(c => c.Type, StringComparer.Ordinal).ToArray();
        return (edges, candidates);
    }

    private static async Task<(Inventory, string[])> Build(string project, Marker[] markers)
    {
        var temp = Directory.CreateTempSubdirectory("ch-discover-");
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "ch-arch-markers.json"), JsonSerializer.Serialize(markers));
            var targets = Path.Combine(AppContext.BaseDirectory, "discovery", "Discovery.targets");
            var evaluated = Path.Combine(temp.FullName, "build.json");
            var info = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "build", project, "-c", "Release", "--no-incremental", "--nologo", "-v:q", "-m:1",
                    "-p:UseSharedCompilation=false",
                    "-p:ChDiscoveryProject=" + Path.GetFullPath(project), "-p:ChDiscoveryDir=" + temp.FullName,
                    "-getItem:ProjectReference", "-getResultOutputFile:" + evaluated }
            };
            await Compiler.AddExtension(info, project, targets);
            using var child = Process.Start(info) ?? throw new Problem("DISC001", "Cannot run dotnet build.");
            var stdout = Compiler.ReadError(child.StandardOutput);
            var stderr = Compiler.ReadError(child.StandardError);
            await Task.WhenAll(stdout, stderr, child.WaitForExitAsync());
            var file = Path.Combine(temp.FullName, "discovery.sarif");
            var failure = new Problem("DISC001", "Incomplete discovery. " + (await stdout ?? await stderr ??
                "Check the Release build and enable analyzers for a single target framework."));
            if (!File.Exists(file) || !File.Exists(evaluated)) throw failure;
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            var rows = document.RootElement.GetProperty("runs").EnumerateArray().Single().GetProperty("results").EnumerateArray();
            // An existing strict analyzer may block the exact mutation under review. Never suppress it.
            var errors = rows.Where(r => r.GetProperty("level").GetString() == "error").ToArray();
            if (child.ExitCode != 0 && errors.Length == 0 ||
                errors.Any(e => e.GetProperty("ruleId").GetString() is not ("FC012" or "FC012U")) ||
                rows.Any(r => r.GetProperty("ruleId").GetString() == "AD0001")) throw failure;
            using var built = JsonDocument.Parse(File.ReadAllBytes(evaluated));
            return (ReadInventory(rows, failure), Compiler.References(built.RootElement.GetProperty("Items")).Paths);
        }
        finally { temp.Delete(true); }
    }

    internal static Inventory ReadInventory(JsonElement.ArrayEnumerator rows, Problem failure)
    {
        var receipts = rows.Where(r => r.GetProperty("ruleId").GetString() == "CHDISC001").ToArray();
        if (receipts.Length != 1 || receipts[0].TryGetProperty("suppressions", out _)) throw failure;
        var raw = receipts[0].GetProperty("properties").GetProperty("customProperties").GetProperty("inventory").GetString();
        var inventory = JsonSerializer.Deserialize<Inventory>(raw!) ?? throw failure;
        Fact Relative(Fact f) => f with { Site = f.Site with { File = Path.GetRelativePath(".", f.Site.File).Replace('\\', '/') } };
        return inventory with
        {
            Types = [.. inventory.Types.Select(t => t with { Evidence = [.. t.Evidence.Select(Relative)] })],
            Edges = [.. inventory.Edges.Select(e => e with { Evidence = [.. e.Evidence.Select(Relative)] })]
        };
    }

    private static void Print(DiscoveryReport report)
    {
        Console.WriteLine($"Discovery · {report.Project} · {report.Entities.Length} types");
        Console.WriteLine($"Analyzed {string.Join(", ", report.Scope.Analyzed)}");
        if (report.Scope.NotAnalyzed.Length > 0) Console.WriteLine($"Not analyzed {string.Join(", ", report.Scope.NotAnalyzed)}");
        foreach (var m in report.Markers) Console.WriteLine($"{m.Marker.Type} {m.Status} {string.Join(", ", m.Matches)}");
        foreach (var t in report.Entities)
        {
            Console.WriteLine($"{t.Type}  {t.Classification} ({t.Score})  {t.RootStatus}");
            if (t.Review != null) Console.WriteLine($"  Review: {t.Review}");
            foreach (var reason in t.Reasons) Console.WriteLine($"  {reason}");
            foreach (var f in t.Evidence) Console.WriteLine($"  {f.Kind}  {f.Detail}  {f.Site.File}:{f.Site.Line}");
        }
        foreach (var edge in report.Ownership)
        {
            Console.WriteLine($"{edge.Owner}.{edge.Field} -> {edge.Child}  {edge.Status}");
            foreach (var reason in edge.Reasons) Console.WriteLine($"  {reason}");
        }
        if (report.Proposal is { } change)
        {
            Console.WriteLine("Pragmatic changes eligible self-writes to review. Ordinary builds become advisory. Enforce with ch-arch check.");
            Console.WriteLine(change.Diff);
            if (!change.Applied) Console.WriteLine("Run ch-arch adopt with the same --entity options to compare the findings under both policies.");
            Console.WriteLine(change.Applied ? $"Updated {report.Policy}" :
                "Review the pragmatic policy change. Repeat with --approve " + change.Approval);
        }
        else Console.WriteLine("No policy change. Use --entity with an exact candidate name to preview.");
    }
}
