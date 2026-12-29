namespace Matching;

public enum Kind { RealmRole, ClientRole, Queue }
public enum Level { Pass, Review, Block, CheckFailed }
public sealed record Key(Kind Kind, string Space, string Owner, string Name);
public sealed record Need(string At, Key? Key, Level Prior, string Reason);
public sealed record Offer(string At, Key Key, Level Prior, string Reason);
public sealed record Batch(string Snapshot, string Catalog, bool Complete, Need[] Needs, Offer[] Offers);
public sealed record Row(string At, string[] Partners, Level Level, string Code);
public sealed record Report(Level Level, Row[] Rows, string[] Unused, string[] Issues);

public static class Match
{
    private static bool Bad(string text) => string.IsNullOrWhiteSpace(text) || text != text.Trim() || text.Any(char.IsControl);
    private static bool Invalid(Key k) => Bad(k.Space) || Bad(k.Name) ||
        (k.Kind == Kind.RealmRole ? k.Owner != "" : Bad(k.Owner));
    private static Report Fail(string code) => new(Level.CheckFailed, [], [], [code]);

    // Different consumers can require the same role. Several possible
    // definitions of that role must never collapse to one arbitrary partner.
    public static Report Join(Batch b)
    {
        if (Bad(b.Snapshot) || b.Snapshot != b.Catalog) return Fail("SnapshotMismatch");
        if (b.Needs.Any(n => n == null || Bad(n.At) || Bad(n.Reason) || n.Key != null && Invalid(n.Key)) ||
            b.Offers.Any(o => o == null || Bad(o.At) || Bad(o.Reason) || o.Key == null || Invalid(o.Key)) ||
            b.Needs.Select(n => n.At).Distinct().Count() != b.Needs.Length ||
            b.Offers.Select(o => o.At).Distinct().Count() != b.Offers.Length)
            return Fail("InvalidIdentity");
        var unused = b.Offers.Where(o => !b.Needs.Any(n => n.Key == o.Key)).Select(o => o.At)
            .Order(StringComparer.Ordinal).ToArray();
        var rows = b.Needs.OrderBy(n => n.At, StringComparer.Ordinal).Select(n =>
        {
            var found = b.Offers.Where(o => n.Key == o.Key).OrderBy(o => o.At, StringComparer.Ordinal).ToArray();
            var partners = found.Select(o => o.At).ToArray();
            var level = n.Prior is Level.CheckFailed or Level.Block ? n.Prior :
                found.Any(o => o.Prior == Level.CheckFailed) ? Level.CheckFailed :
                found.Length > 1 || n.Key == null ? Level.Review :
                found.Length == 0 ? (b.Complete ? Level.Block : Level.Review) :
                found[0].Prior == Level.Block ? Level.Block :
                n.Prior == Level.Review || found[0].Prior == Level.Review ? Level.Review : Level.Pass;
            var code = n.Prior is Level.CheckFailed or Level.Block || n.Key == null ? n.Reason :
                level == Level.CheckFailed ? found.First(o => o.Prior == Level.CheckFailed).Reason :
                found.Length > 1 ? "Ambiguous" : found.Length == 0 ? (b.Complete ? "Missing" : "Incomplete") :
                found[0].Prior != Level.Pass ? found[0].Reason : n.Prior != Level.Pass ? n.Reason : "Linked";
            return new Row(n.At, partners, level, code);
        }).ToArray();
        string[] issues = [
            .. (b.Complete ? new string[0] : new[] { "PartialCatalog" }),
            .. (rows.Length == 0 ? new[] { "NoRequirements" } : new string[0]),
            .. (unused.Length == 0 ? new string[0] : new[] { "UnusedDefinitions" })
        ];
        var levels = rows.Select(r => r.Level).Concat(b.Offers.Select(o => o.Prior)).ToArray();
        return new(levels.Any(l => l == Level.CheckFailed) ? Level.CheckFailed :
            levels.Any(l => l == Level.Block) ? Level.Block :
            issues.Length > 0 || levels.Any(l => l == Level.Review) ? Level.Review : Level.Pass, rows, unused, issues);
    }
}
