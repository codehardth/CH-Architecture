namespace Discovery;

public sealed record Fact(string Project, string Type, string Term, string Kind, string Target, string File, int Line);
public sealed record Context(string Type, string Project, string? Candidate, string Status, Fact[] Evidence);

public static class Contexts
{
    // A namespace term is a seed. Follow bound symbols for ownership, contracts and dependencies.
    // Consuming an event from a different module does not transfer its ownership.
    public static Context[] Infer(Fact[] facts)
    {
        var declarations = facts.Where(f => f.Kind == "term").ToArray();
        return declarations.Select(d => Decide(d, declarations, facts)).ToArray();
    }

    static Context Decide(Fact d, Fact[] declarations, Fact[] facts)
    {
        var edges = facts.Where(e => e.Type == d.Type || e.Target == d.Type).ToArray();
        var owners = edges.Where(e => e.Kind == "store" && e.Target == d.Type && e.Term != "")
            .Select(e => e.Term).Distinct().ToArray();
        var neighbors = edges.Where(e => e.Type == d.Type && e.Kind is "store" or "uses" or "publish" or "owns")
            .Select(e => e.Target).ToArray();
        var terms = declarations.Where(t => neighbors.Any(n => n == t.Type) && t.Term != "")
            .Select(t => t.Term).Distinct().ToArray();
        var inferred = owners.Length > 0 ? owners : terms;
        var term = d.Term.Length > 0 ? d.Term : inferred.Length == 1 ? inferred[0] : null;
        var competing = owners.Any(o => o != term) || d.Term == "" && inferred.Length > 1;
        var backed = edges.Any(e => e.Kind is "store" or "publish" or "handle" or "owns" or "uses");
        var status = competing ? "conflict" : term == null || !backed ? "uncertain" : "candidate";
        return new(d.Type, d.Project, term, status, edges);
    }
}
