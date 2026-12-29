using Architecture.Policy;

namespace ChArch;

// Apply two policies to the same compiler receipt. Nothing is built again, so every difference comes from the policy.
internal sealed record PolicyImpact(PolicyImpact.Verdict Current, PolicyImpact.Verdict Proposed, PolicyImpact.Change[] Changes,
    PolicyImpact.Finding[] Added, PolicyImpact.Finding[] Removed, int Unchanged, PolicyImpact.Entity[] Entities)
{
    internal sealed record Verdict(string Profile, string Status, int Exit, int Blocking, int Review, int Unresolved);
    internal sealed record Finding(string Rule, string Severity, string Message, string File, int Line, int Column, string? Subject);
    internal sealed record Change(string Type, Finding Current, Finding Proposed, string Reason);
    internal sealed record Remaining(string Rule, string Severity, string Category, int Count);
    // Every finding inside a selected type, so that a selection with little effect is easy to see.
    internal sealed record Entity(string Type, int ToReview, int Removed, Remaining[] Remaining);

    internal static PolicyImpact Compare(Report current, Report proposed, string[] selected, Unresolved mode)
    {
        // The policy can rename FC012 to FC012M. The position and the resolved operation stay the same.
        // A name without effect points into the policy, where the proposal moves lines.
        static (string, string?, int, int, Anchor?) Site(Diagnostic d) => d.Id == "SPEC007" ? (d.Id, d.File, 0, 0, d.Anchor) :
            (d.Id == "FC012M" ? "FC012" : d.Id, d.File, d.Line, d.Column, d.Anchor);
        var before = current.Diagnostics.ToLookup(Site);
        var after = proposed.Diagnostics.ToLookup(Site);
        var pairs = before.SelectMany(g => g.Zip(after[g.Key])).ToArray();
        var changes = pairs.Where(p => p.First.Id != p.Second.Id || p.First.Severity != p.Second.Severity).ToArray();
        Diagnostic[] removed = [.. before.SelectMany(g => g.Skip(after[g.Key].Count()))];
        var still = mode == Unresolved.Block ? " The unresolved: block setting still blocks it." : "";
        return new(Summary(current, mode), Summary(proposed, mode),
            [.. changes.Select(p => new Change(p.Second.SelfType!, Describe(p.First), Describe(p.Second),
                $"The method changes a field or automatic property that {p.Second.SelfType} declares itself.{still}"))],
            [.. after.SelectMany(g => g.Skip(before[g.Key].Count())).Select(Describe)],
            [.. removed.Select(Describe)],
            pairs.Length - changes.Length,
            [.. selected.Select(type => new Entity(type, changes.Count(p => p.Second.SelfType == type && !Blocks(p.Second, mode)),
                removed.Count(d => Inside(d, type)),
                [.. proposed.Diagnostics.Where(d => (d.Id == "FC012U" || Blocks(d, mode)) && Inside(d, type))
                    .GroupBy(d => (d.Id, d.Severity, Category(d)))
                    .Select(g => new Remaining(g.Key.Id, g.Key.Severity, g.Key.Item3, g.Count()))
                    .OrderBy(r => r.Rule, StringComparer.Ordinal).ThenByDescending(r => r.Count).ThenBy(r => r.Category, StringComparer.Ordinal)]))]);
    }

    // Use the gate's own decision, so that the counts always explain the verdict.
    private static bool Blocks(Diagnostic d, Unresolved mode) => Adapter.Decide(mode, [d]).Exit == 1;

    // An unresolved finding is counted on its own, and also as blocking when the policy says so.
    private static Verdict Summary(Report r, Unresolved mode) => new(r.Purity?.Profile ?? "strict", r.Status, r.Exit,
        r.Diagnostics.Count(d => Blocks(d, mode)), r.Diagnostics.Count(d => d.Id != "FC012U" && !Blocks(d, mode)),
        r.Diagnostics.Count(d => d.Id == "FC012U"));

    private static Finding Describe(Diagnostic d) => new(d.Id, d.Severity, d.Message, d.File!, d.Line, d.Column, d.Anchor?.Subject);

    // Anchors use documentation ids such as M:Shop.Stock.Receive.
    private static bool Inside(Diagnostic d, string type) =>
        d.Anchor?.Subject is ['M' or 'P' or 'F' or 'E', ':', .. var member] && member.StartsWith(type + ".", StringComparison.Ordinal);

    private static string Category(Diagnostic d) => Guidance.Enrich(d).Guidance?.Category ?? d.Message.Split(": ", 2)[0];
}
