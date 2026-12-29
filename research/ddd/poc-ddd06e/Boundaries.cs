namespace Discovery;

public sealed record Link(string Owner, string Collection, string Child);
public sealed record ReferenceRule(string From, string To);
public sealed record Observation(Link Link, string Kind, string Detail, string File, int Line, int Column);
public sealed record Edge(Link Link, string Role, string Persistence, Observation[] Evidence);
public sealed record Finding(Observation Site, string Decision, string Reason);
public sealed record RootReview(string Type, string Status, string Role, Fact[] Evidence, Observation[] OwnershipEvidence);

public static class Boundaries
{
    public static Edge[] Graph(Observation[] sites) => sites.Where(s => s.Kind == "collection")
        .Select(s => Describe(s.Link, sites)).ToArray();

    static Edge Describe(Link link, Observation[] sites)
    {
        var evidence = sites.Where(s => s.Link == link).ToArray();
        bool Has(string kind) => evidence.Any(s => s.Kind == kind);
        var shared = sites.Any(s => s.Kind == "collection" && s.Link.Child == link.Child &&
            s.Link != link);
        var owned = !shared && link.Owner != link.Child && Has("allocated") && Has("created") &&
            (Has("added") || Has("populated")) && !Has("unknown-origin") && !Has("unknown-storage");
        var path = owned && Has("mapping") && Has("root-save") && !Has("child-save") &&
            !Has("child-contract") ? "Cascade" : "Unknown";
        return new(link, owned ? "Child" : "Unresolved", path, evidence);
    }

    // Feed proven creation + insertion pairs back into the existing lifecycle and ranking rules.
    public static Fact[] Relations(Edge[] edges, Observation[] sites, Fact[] facts) =>
        sites.Where(s => s.Kind is "added" or "populated" && edges.Any(e => e.Role == "Child" && e.Link == s.Link))
            .Select(s => facts.First(f => f.Kind == "term" && f.Type == s.Link.Owner) with
                { Kind = "owns", Target = s.Link.Child, File = s.File, Line = s.Line }).ToArray();

    public static RootReview[] Review(Entity[] entities, Edge[] edges) => entities.Select(e =>
    {
        var incoming = edges.Where(edge => edge.Link.Child == e.Type).ToArray();
        var child = incoming.Any(i => i.Role == "Child");
        var evidence = incoming.SelectMany(i => i.Evidence).ToArray();
        var conflict = child && evidence.Any(s => s.Kind is "child-save" or "child-contract");
        return new RootReview(e.Type, conflict ? "Conflict" : e.RootStatus,
            child ? "Child" : incoming.Length > 0 ? "Unresolved" : "NoObservedOwner", e.Evidence, evidence);
    }).ToArray();

    public static Finding[] Check(Observation[] sites, Edge[] edges, RootReview[] reviews,
        Link[] approved, ReferenceRule[] forbidden) => sites.Where(s =>
            s.Kind is "root-write" or "child-write" or "list-write" or "snapshot-write" or "indirect-write" or "reference")
        .Select(s => Decide(s, edges, reviews, approved, forbidden)).ToArray();

    static Finding Decide(Observation site, Edge[] edges, RootReview[] reviews, Link[] approved,
        ReferenceRule[] forbidden)
    {
        var link = site.Link;
        var source = reviews.First(r => r.Type == link.Owner);
        var target = reviews.First(r => r.Type == link.Child);
        if (source.Status == "Conflict" || target.Status == "Conflict")
            return new(site, "Review", "domain-owner-conflict");
        if (site.Kind == "reference")
        {
            var restricted = forbidden.Any(r => r.From == source.Type && r.To == target.Type);
            return restricted ? new(site, "Violation", "restricted-reference") :
                new(site, "Unrestricted", "no-reference-rule");
        }
        if (!edges.Any(e => e.Link == link && e.Role == "Child"))
            return new(site, "Review", "unresolved-ownership");
        if (!approved.Any(a => a == link))
            return new(site, "Review", "unconfirmed-boundary");
        return site.Kind switch
        {
            "indirect-write" => new(site, "Review", "indirect-receiver"),
            "root-write" => new(site, "Allowed", "through-root"),
            "snapshot-write" => new(site, "Allowed", "detached-container"),
            "list-write" => new(site, "Violation", "leaked-collection"),
            _ => new(site, "Violation", "leaked-child")
        };
    }
}
