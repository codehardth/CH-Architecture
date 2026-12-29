namespace Discovery;

public sealed record Aggregate(string Type, string Status, string[] Owners, Fact[] Evidence);

public static class Aggregates
{
    public static Aggregate[] Infer(Fact[] facts) =>
        facts.Where(f => f.Kind == "identity").Select(id => Decide(id.Type, facts)).ToArray();

    static Aggregate Decide(string type, Fact[] facts)
    {
        var evidence = facts.Where(f => f.Type == type || f.Target == type).ToArray();
        var owners = evidence.Where(f => f.Kind == "owns" && f.Target == type).Select(f => f.Type).Distinct().ToArray();
        var stored = evidence.Any(f => f.Kind is "store" or "repository" && f.Target == type);
        var changes = evidence.Any(f => f.Kind == "transition" && f.Type == type);
        var status = owners.Length > 1 || owners.Length > 0 && stored ? "conflict" :
            owners.Length == 1 ? "child" : stored && changes ? "root-candidate" : "uncertain";
        return new(type, status, owners, evidence);
    }
}
