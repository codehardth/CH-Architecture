namespace Drift;

// Each adapter owns its scoped identities. Origin locators are evidence, never keys.
public sealed record Edge(string Source, string Subject, string Relation, string Target);
public sealed record Fact(Edge Key, string Origin, bool Observed);
public sealed record Source(string Name, bool Complete);
public sealed record Snapshot(string Dataset, string Revision, Source[] Sources, Fact[] Facts, string[] Warnings);
public sealed record Change(Edge Key, string Kind, string[] Before, string[] After);
public sealed record Delta(string Verdict, Change[] Changes, string[] Issues);

public static class Evolution
{
    private static bool Bad(string s) => string.IsNullOrWhiteSpace(s) || s != s.Trim() || s.Any(char.IsControl);
    private static bool Invalid(Snapshot x) =>
        Bad(x.Dataset) || Bad(x.Revision) || x.Sources.Length == 0 ||
        x.Sources.Any(s => s == null || Bad(s.Name)) ||
        x.Sources.Select(s => s.Name).Distinct().Count() != x.Sources.Length ||
        x.Warnings.Any(Bad) || x.Facts.Any(f => f == null || f.Key == null || Bad(f.Key.Subject) ||
            Bad(f.Key.Relation) || Bad(f.Key.Target) || Bad(f.Origin) || !x.Sources.Any(s => s.Name == f.Key.Source));

    // Time can pass without a commit. The same revision may be read again only if it says the same thing.
    private static bool Same(Snapshot a, Snapshot b)
    {
        bool Within(Snapshot x, Snapshot y) => x.Facts.All(f => y.Facts.Any(o => o == f)) &&
            x.Sources.All(s => y.Sources.Any(o => o == s)) && x.Warnings.All(w => y.Warnings.Any(o => o == w));
        return Within(a, b) && Within(b, a);
    }

    public static Edge[] Ordered(Edge[] keys) => keys.Distinct()
        .OrderBy(k => k.Source, StringComparer.Ordinal).ThenBy(k => k.Subject, StringComparer.Ordinal)
        .ThenBy(k => k.Relation, StringComparer.Ordinal).ThenBy(k => k.Target, StringComparer.Ordinal).ToArray();

    private static string[] Origins(Fact[] facts) =>
        facts.Select(f => f.Origin).Distinct().Order(StringComparer.Ordinal).ToArray();

    public static Delta Compare(Snapshot baseline, Snapshot candidate)
    {
        if (Invalid(baseline) || Invalid(candidate)) return new("CheckFailed", [], ["InvalidSnapshot"]);
        if (baseline.Dataset != candidate.Dataset || baseline.Revision == candidate.Revision && !Same(baseline, candidate))
            return new("CheckFailed", [], ["IdentityMismatch"]);
        var all = new[] { baseline, candidate };
        var providers = all.SelectMany(x => x.Sources).Select(s => s.Name).Distinct().ToArray();
        bool Complete(Snapshot x, string name) => x.Sources.Any(s => s.Name == name && s.Complete);
        string[] Gaps(Snapshot x) => x.Warnings.Concat(providers.Where(p => !Complete(x, p))
                .Select(p => "Incomplete/" + p)).Select(w => x.Revision + "/" + w).ToArray();
        var issues = Gaps(baseline).Concat(Gaps(candidate)).Distinct().Order(StringComparer.Ordinal).ToArray();
        var keys = Ordered(all.SelectMany(x => x.Facts).Select(f => f.Key).ToArray());
        var changes = keys.Select(k =>
        {
            var a = baseline.Facts.Where(f => f.Key == k).ToArray();
            var b = candidate.Facts.Where(f => f.Key == k).ToArray();
            var was = a.Any(f => f.Observed);
            var now = b.Any(f => f.Observed);
            var kind = was && now ? "Stable" :
                a.Length == 0 && now && Complete(baseline, k.Source) ? "Added" :
                b.Length == 0 && was && Complete(candidate, k.Source) ? "Removed" :
                was && b.Length > 0 ? "WeakerEvidence" : now && a.Length > 0 ? "Confirmed" : "Unknown";
            return new Change(k, kind, Origins(a), Origins(b));
        }).Where(c => c.Kind != "Stable").ToArray();
        var verdict = issues.Length > 0 || changes.Any(c => c.Kind is not ("Added" or "Removed"))
            ? "Review" : changes.Length > 0 ? "Changed" : "Stable";
        return new(verdict, changes, issues);
    }
}
