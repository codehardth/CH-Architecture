using Discovery;
using Endpoints;

public sealed record Omission(string Key, string[] Reasons);
public sealed record Export(Graph Graph, Omission[] Omitted);

public static class Projection
{
    private static Origin At(int line) => new(Provider.AspNetCore, FixtureSource.Path, $"L{line}", Confidence.Observed);

    // The DISC01 graph stores declarations. Fallback selection belongs in the paired runtime report.
    // An endpoint with an open issue is left out and named, and the source is then Partial. DISC01 turns
    // that into Review, so one health check does not hide the endpoints that could be read.
    public static Export Create(Entry[] entries, FixtureSource source)
    {
        var capture = new Capture();
        var omitted = new List<Omission>();
        foreach (var entry in entries)
        {
            var route = entry.Route;
            if (entry.Issues.Length != 0 || route.Handler == null)
            {
                omitted.Add(new(route.Key, entry.Issues));
                continue;
            }
            var location = source.Resolve(route);
            var at = At(location.Mapping);
            var service = capture.Node(Kind.Service, "demo", "sample", at);
            var endpoint = capture.Node(Kind.Endpoint, service.Name, route.Key, at);
            capture.Add(service, Relation.Exposes, endpoint, at);
            capture.Add(endpoint, Relation.HandledBy, capture.Node(Kind.Handler, service.Name, route.Handler, at), at);
            foreach (var rule in location.Rules)
            {
                var origin = At(rule.Line);
                if (rule.Policy == null)
                    capture.Add(endpoint, Relation.UsesDefaultPolicy, null, origin);
                else
                    capture.Add(endpoint, Relation.UsesPolicy,
                        capture.Node(Kind.Policy, service.Name, rule.Policy, origin), origin);
            }
            if (location.Anonymous is int line)
                capture.Add(endpoint, Relation.Anonymous, null, At(line));
            else if (location.Rules.Length == 0)
                capture.Add(endpoint, Relation.NoAuthorizationMetadata, null, at);
        }
        var coverage = omitted.Count == 0 ? Coverage.Complete : Coverage.Partial;
        return new(Wire.Normalize(new(Model.Schema, "disc02-declarations", [Provider.AspNetCore],
            [new(Provider.AspNetCore, coverage)], capture.Facts)), omitted.ToArray());
    }
}
