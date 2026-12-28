using Discovery;
using Endpoints;

public sealed class IncompleteEvidence(string key) : Exception($"Cannot project {key} without evidence loss");

public static class Projection
{
    private static Origin At(int line) => new(Provider.AspNetCore, FixtureSource.Path, $"L{line}", Confidence.Observed);

    // The DISC01 graph stores declarations. Fallback selection belongs in the paired runtime report.
    public static Graph Create(Entry[] entries, FixtureSource source)
    {
        var capture = new Capture();
        foreach (var entry in entries)
        {
            var route = entry.Route;
            if (entry.Issues.Length != 0 || route.Handler == null)
                throw new IncompleteEvidence(route.Key);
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
        return Wire.Normalize(new(Model.Schema, "disc02-declarations", [Provider.AspNetCore],
            [new(Provider.AspNetCore, Coverage.Complete)], capture.Facts));
    }
}
