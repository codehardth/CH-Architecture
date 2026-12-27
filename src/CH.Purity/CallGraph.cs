namespace CH.Architecture;

public enum Verdict { Pass, Review, Block }
public sealed record Issue(Finding Finding, IReadOnlyList<Link> Path);
public sealed record Trace(string Entry, Verdict Verdict, IReadOnlyList<Issue> Issues);

/// <summary>Breadth-first traversal from POC-05 scan.py. Keeps one shortest path per reached body.</summary>
public sealed class CallGraph(IEnumerable<string> nodes, IEnumerable<Link> calls, IEnumerable<Finding> findings)
{
    readonly HashSet<string> nodes = new(nodes, StringComparer.Ordinal);
    readonly ILookup<string, Link> calls = calls
        .OrderBy(e => e.Site.File, StringComparer.Ordinal).ThenBy(e => e.Site.Line).ThenBy(e => e.Site.Column)
        .ThenBy(e => e.To, StringComparer.Ordinal).ThenBy(e => e.Kind, StringComparer.Ordinal)
        .ToLookup(e => e.From, StringComparer.Ordinal);
    readonly ILookup<string, Finding> findings = findings.ToLookup(f => f.Owner, StringComparer.Ordinal);

    public IEnumerable<string> Nodes => nodes;

    public Trace Trace(string entry, int maxDepth = 16, int maxMethods = 128)
    {
        if (!nodes.Contains(entry)) throw new ArgumentException("Missing entry: " + entry);
        var paths = new Dictionary<string, Link[]>(StringComparer.Ordinal) { [entry] = [] };
        var pending = new Queue<string>([entry]);
        var issues = new List<Issue>();
        while (pending.TryDequeue(out var node))
        {
            var path = paths[node];
            issues.AddRange(findings[node].Select(f => new Issue(f, path)));
            foreach (var edge in calls[node])
            {
                if (paths.ContainsKey(edge.To)) continue;
                if (path.Length >= maxDepth || paths.Count >= maxMethods)
                {
                    var limit = path.Length >= maxDepth ? "maxDepth" : "maxMethods";
                    issues.Add(new Issue(new Finding(node, "FC012U", $"{limit} reached before {edge.To}", edge.Site, false), path));
                    continue;
                }
                paths[edge.To] = [.. path, edge];
                pending.Enqueue(edge.To);
            }
        }
        issues = [.. issues.OrderBy(i => i.Finding.Id, StringComparer.Ordinal).ThenBy(i => i.Path.Count)
            .ThenBy(i => i.Finding.Owner, StringComparer.Ordinal).ThenBy(i => i.Finding.Site.Line)
            .ThenBy(i => i.Finding.Site.Column).ThenBy(i => i.Finding.Detail, StringComparer.Ordinal)];
        var verdict = issues.Any(i => i.Finding.Id == "FC012") ? Verdict.Block : issues.Count > 0 ? Verdict.Review : Verdict.Pass;
        return new Trace(entry, verdict, issues);
    }
}
