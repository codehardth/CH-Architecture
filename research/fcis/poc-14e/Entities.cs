namespace Discovery;

public sealed record Entity(string Type, int Score, string Classification, string RootStatus,
    string[] Owners, Fact[] Evidence);

public static class Entities
{
    public static Entity[] Rank(Fact[] facts, Aggregate[] lifecycle) =>
        facts.Where(f => f.Kind == "concrete")
            .Select(c => Assess(c.Type, facts, lifecycle.FirstOrDefault(a => a.Type == c.Type)))
            .OrderByDescending(e => e.Score).ThenBy(e => e.Type, StringComparer.Ordinal).ToArray();

    static Entity Assess(string type, Fact[] facts, Aggregate? previous)
    {
        var evidence = facts.Where(f => f.Type == type || f.Target == type && f.Kind is "store" or "repository" or "persist" or "owns").ToArray();
        bool Has(string kind) => evidence.Any(f => f.Type == type && f.Kind == kind);
        var owners = evidence.Where(f => f.Kind == "owns" && f.Target == type)
            .Select(f => f.Type).Distinct().ToArray();
        var stored = evidence.Any(f => f.Kind is "store" or "repository" && f.Target == type);
        var declared = Has("declared");
        var conventional = Has("convention");
        var inferred = previous?.Status == "root-candidate";
        var conflict = previous?.Status == "conflict" || owners.Length > 1 ||
            owners.Length != 0 && (declared || conventional || stored);
        var status = conflict ? "Conflict" : declared ? "Declared" :
            conventional ? "Candidate" : inferred ? "Inferred" : "Uncertain";

        // Each independent signal contributes at most once, regardless of method or marker count.
        var score = (Has("identity") ? 2 : 0) + (Has("entity-marker") ? 3 : 0)
            + (Has("transition") ? 1 : 0) + (Has("mapping") ? 3 : 0)
            + (Has("owns") || owners.Length > 0 ? 1 : 0) + (stored ? 1 : 0)
            + (conventional || declared ? 3 : 0);
        var value = Has("value-marker");
        var classification = conflict || value && score >= 3 ? "Review" :
            value ? "ValueObject" : score >= 3 ? "EntityCandidate" : "Uncertain";
        return new(type, score, classification, status, owners, evidence);
    }
}
