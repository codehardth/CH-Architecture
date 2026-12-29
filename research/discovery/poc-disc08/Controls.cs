using Discovery;
using Drift;

// The graph adapter already rejects or flags most of these, so the comparator is called directly.
public static class Controls
{
    public static int Verify(Graph graph)
    {
        var key = new Edge("A", "subject", "relation", "target");
        var seen = new Drift.Fact(key, "file", true);
        var guess = seen with { Observed = false };
        var full = new Snapshot("data", "1", [new("A", true)], [seen], []);
        var next = full with { Revision = "2" };
        (string Name, Snapshot Before, Snapshot After, string Verdict, string Kinds)[] cases = [
            ("same facts", full, next, "Stable", ""),
            ("same revision", full, full with { Facts = [seen, seen] }, "Stable", ""),
            ("same revision with other facts", full, full with { Facts = [] }, "CheckFailed", ""),
            ("same revision with other coverage", full, full with { Sources = [new("A", false)] }, "CheckFailed", ""),
            ("same revision with a warning", full, full with { Warnings = ["Partial"] }, "CheckFailed", ""),
            ("same revision without its warning", full with { Warnings = ["Partial"] }, full, "CheckFailed", ""),
            ("inferred only", full with { Facts = [guess] }, next with { Facts = [guess] }, "Review", "Unknown"),
            ("inferred addition", full with { Facts = [] }, next with { Facts = [guess] }, "Review", "Unknown"),
            ("inferred removal", full with { Facts = [guess] }, next with { Facts = [] }, "Review", "Unknown"),
            ("weaker evidence", full, next with { Facts = [guess] }, "Review", "WeakerEvidence"),
            ("confirmed", full with { Facts = [guess] }, next, "Review", "Confirmed"),
            ("both kinds of evidence", full, next with { Facts = [guess, seen] }, "Stable", ""),
            ("new source", full, next with { Sources = [new("A", true), new("B", true)] }, "Review", ""),
            ("duplicate source", full, next with { Sources = [new("A", true), new("A", false)] }, "CheckFailed", ""),
            ("no source", full with { Sources = [], Facts = [] }, next, "CheckFailed", ""),
            ("no source on either side", full with { Sources = [], Facts = [] }, next with { Sources = [], Facts = [] }, "CheckFailed", ""),
            ("fact without a source", full, next with { Facts = [seen, seen with { Key = key with { Source = "B" } }] }, "CheckFailed", ""),
            ("blank origin", full, next with { Facts = [seen with { Origin = "" }] }, "CheckFailed", ""),
            ("blank warning", full, next with { Warnings = [""] }, "CheckFailed", ""),
            ("invalid baseline", full with { Facts = [seen with { Origin = " file" }] }, next, "CheckFailed", "")
        ];
        foreach (var (name, before, after, verdict, kinds) in cases)
        {
            var delta = Evolution.Compare(before, after);
            if (delta.Verdict != verdict || string.Join(",", delta.Changes.Select(c => c.Kind)) != kinds)
                throw new InvalidDataException("Control " + name);
        }
        // An export that claims to be complete but holds nothing cannot prove that everything was removed.
        var emptied = Graphs.Compare(graph,
            graph with { Facts = graph.Facts.Where(f => f.Origin.Provider != Provider.Keycloak).ToArray() });
        if (emptied.Verdict != "Review" || emptied.Changes.Length == 0 || emptied.Changes.Any(c => c.Kind != "Unknown"))
            throw new InvalidDataException("Control empty export");
        return cases.Length + 1;
    }
}
