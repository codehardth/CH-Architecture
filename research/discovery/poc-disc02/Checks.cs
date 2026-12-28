using Discovery;
using Endpoints;

public sealed record Probe(string Name, string[]? Claims);
public sealed record Run(Selection Selected, int? PolicySettingLine, int[] Status);
public sealed record Evidence(Observation Route, Location Source, Run FallbackOff, Run FallbackOn);
public sealed record Control(string Case, string Result);

public static class Checks
{
    public static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException($"Failed {label}");
    }

    // Test oracle for this application only. The reader and the source resolver cannot access it.
    private sealed record Expected(string Key, string Layers, string?[] Policies, bool Anonymous = false);
    private static readonly Expected[] Cases = [
        new("GET /api/invoices/status", "Controller", ["tenant"], true),
        new("GET /api/invoices/{id:int}", "Controller Action", ["tenant", "read"]),
        new("POST /api/invoices", "Controller Action", ["tenant", "write"]),
        new("GET /api/profile", "Action", [null]),
        new("GET /api/profile/info", "", []),
        new("GET /api/orders/status", "Group Group", ["tenant", "read"], true),
        new("GET /api/orders/{id:int}", "Group Group", ["tenant", "read"]),
        new("PATCH /api/orders/batch", "Group Group Endpoint", ["tenant", "read", "write"]),
        new("PUT /api/orders/batch", "Group Group Endpoint", ["tenant", "read", "write"]),
        new("GET /me", "Endpoint", [null]),
        new("POST /me", "Endpoint", ["write"]),
        new("GET /info", "", []),
        new("GET /ping", "", [], true)
    ];

    public static Probe[] Profiles()
    {
        string[] claims = ["tenant", "read", "write", "fallback"];
        return [new("anonymous", null), .. Enumerable.Range(0, 1 << claims.Length).Select(mask =>
        {
            var values = claims.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            return new Probe(mask == 0 ? "signed" : string.Join("+", values), values);
        })];
    }

    private static int ExpectedStatus(Expected test, bool fallback, Probe profile)
    {
        if (test.Anonymous || (test.Policies.Length == 0 && !fallback)) return 200;
        if (profile.Claims == null) return 401;
        string?[] required = test.Policies.Length == 0 ? ["fallback"] : test.Policies;
        return required.All(p => p == null || profile.Claims.Contains(p)) ? 200 : 403;
    }

    public static async Task<(Entry[] Entries, Run[] Results)> Measure(Harness host, bool fallback,
        FixtureSource source, Probe[] profiles)
    {
        var rows = await EndpointReader.Read(host.Routes, host.Provider);
        Require(rows.Select(x => x.Route.Key).SequenceEqual(Cases.Select(c => c.Key).Order(StringComparer.Ordinal)),
            "complete inventory of method and template pairs");
        Require(rows.Count(x => x.Route.Controller) == 5, "MVC inventory");
        var runs = new List<Run>();
        foreach (var entry in rows)
        {
            var route = entry.Route;
            var test = Cases.Single(x => x.Key == route.Key);
            var location = source.Resolve(route);
            var expected = test.Policies.Length == 0 ? (fallback ? Selection.Fallback : Selection.None)
                : test.Policies[0] == null ? Selection.Default : Selection.Explicit;
            Require(entry.Issues.Length == 0 && entry.Selection == expected && route.Anonymous == test.Anonymous &&
                route.DefaultUsed == (expected == Selection.Default) && route.FallbackUsed == (expected == Selection.Fallback) &&
                test.Policies.SequenceEqual(route.Rules.Select(x => x.Policy)) &&
                string.Join(" ", location.Rules.Select(r => r.Layer)) == test.Layers, $"metadata on {route.Key}");
            var statuses = new List<int>();
            foreach (var profile in profiles)
            {
                var actual = await host.Send(route, profile.Claims);
                var wanted = ExpectedStatus(test, fallback, profile);
                Require(actual == wanted, $"{route.Key} for {profile.Name}, expected {wanted}, received {actual}");
                statuses.Add(actual);
            }
            int? setting = expected is Selection.Default or Selection.Fallback ? source.Setting(expected.ToString()) : null;
            runs.Add(new(entry.Selection, setting, statuses.ToArray()));
        }
        return (rows, runs.ToArray());
    }

    public static void VerifyGraph(Graph graph, Evidence[] rows)
    {
        var back = Wire.Read<Graph>(Wire.Write(graph));
        var report = Wire.Inspect(back);
        Require(report.Quality == Quality.Complete && report.Expected is [Provider.AspNetCore], "DISC01 scope");
        var endpoints = back.Facts.Where(f => f.Relation == Relation.Exposes).Select(f => f.Target!).ToArray();
        Require(endpoints.Length == Cases.Length, "graph cardinality");
        foreach (var e in rows)
        {
            var node = endpoints.Single(n => n.Name == e.Route.Key);
            var facts = back.Facts.Where(f => f.Subject == node).ToArray();
            Require(facts.Single(f => f.Relation == Relation.HandledBy).Target?.Name == e.Route.Handler, "graph handler");
            var actual = facts.Where(f => Model.Authorization(f.Relation))
                .Select(f => (f.Relation, f.Target?.Name, f.Origin.Locator)).ToHashSet();
            var rules = e.Source.Rules.Select(d => (d.Policy == null ? Relation.UsesDefaultPolicy : Relation.UsesPolicy,
                d.Policy, $"L{d.Line}")).ToHashSet();
            if (e.Source.Anonymous is int at) rules.Add((Relation.Anonymous, null, $"L{at}"));
            if (rules.Count == 0) rules.Add((Relation.NoAuthorizationMetadata, null, $"L{e.Source.Mapping}"));
            Require(actual.SetEquals(rules), $"declarations and origins on {node.Name}");
        }
    }
}
