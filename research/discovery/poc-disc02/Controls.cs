using Discovery;
using Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using static Checks;

public static class Controls
{
    private sealed class Extra : IAuthorizationRequirementData
    {
        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new DenyAnonymousAuthorizationRequirement()];
    }

    private sealed class RejectAll : IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context) =>
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }

    private static string Open() => "open";

    private static Endpoint Test(string path, bool verb = true, bool handler = true, params object[] metadata)
    {
        var builder = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse(path), 0);
        if (verb) builder.Metadata.Add(new HttpMethodMetadata(["GET"]));
        if (handler) builder.Metadata.Add(typeof(Controls).GetMethod(nameof(Run))!);
        foreach (var item in metadata) builder.Metadata.Add(item);
        return builder.Build();
    }

    public static async Task<Control[]> Run(Harness host, Entry[] baseline, FixtureSource source, string code)
    {
        var results = new List<Control>();
        var provider = host.Provider;
        void RequireOmitted(string name, Entry row)
        {
            var (graph, omitted) = Projection.Create([row], source);
            Require(graph.Facts.Length == 0 && omitted is [var gap] && gap.Key == row.Route.Key &&
                gap.Reasons.SequenceEqual(row.Issues) && Wire.Inspect(graph).Quality == Quality.Review,
                $"no evidence projected for {name}");
        }

        async Task<Entry> Review(string name, string reason, Endpoint endpoint)
        {
            var row = (await EndpointReader.Read([endpoint], provider)).Single();
            Require(row.Issues.SequenceEqual([reason]), name);
            RequireOmitted(name, row);
            results.Add(new(name, $"Review ({reason})"));
            return row;
        }

        var missing = await Review("Unknown named policy on anonymous route", "MissingPolicy",
            Test("/test", metadata: [new AuthorizeAttribute("missing"), new AllowAnonymousAttribute()]));
        Require(missing is { Selection: Selection.Unresolved, Route.Anonymous: true, Route.MissingPolicy: "missing" },
            "anonymous cannot hide missing policy");
        var roles = await Review("Role list", "Roles", Test("/test", metadata:
            [new AuthorizeAttribute { Roles = "reader,writer" }]));
        Require(roles is { Route.DefaultUsed: false, Route.Rules: [{ Roles: "reader,writer" }] }, "roles are not default");
        var scheme = await Review("Scheme with no named policy", "Schemes",
            Test("/test", metadata: [new AuthorizeAttribute { AuthenticationSchemes = "fixture" }]));
        Require(scheme is { Route.DefaultUsed: true, Route.Rules: [{ Schemes: "fixture" }] }, "scheme with default");
        await Review("Inline policy", "InlinePolicy", Test("/test", metadata:
            [new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()]));
        await Review("Custom requirement", "RequirementData", Test("/test", metadata: [new Extra()]));
        await Review("No HTTP method constraint", "UnboundedMethod", Test("/test", verb: false));
        await Review("No handler metadata", "MissingHandler", Test("/test", handler: false));

        var duplicate = await EndpointReader.Read([Test("/labels/{id:int}"), Test("/LABELS/{other:int}")], provider);
        Require(duplicate.Length == 2 && duplicate.All(x => x.Issues is ["DuplicateRoute"]), "preserve both candidates");
        results.Add(new("Case and parameter names differ", "Review (DuplicateRoute)"));
        var wildcard = await EndpointReader.Read([Test("/labels/{id:int}"), Test("/labels/{id:int}", verb: false)], provider);
        Require(wildcard.Length == 2 && wildcard.All(x => x.Issues.Contains("DuplicateRoute")), "wildcard method overlaps GET");
        results.Add(new("Unbounded method over a GET route", "Review (DuplicateRoute)"));

        // Each of these runs in the real pipeline, where the response differs from the declared policy.
        async Task Live(string name, string key, string? reason, int anonymous, int signed, Harness app)
        {
            await using (app)
            {
                var row = (await EndpointReader.Read(app.Routes, app.Provider)).Single(x => x.Route.Key == key);
                var parts = key.Split(' ');
                var (first, second) = (await app.Status(parts[0], parts[1], null), await app.Status(parts[0], parts[1], []));
                Require((first, second) == (anonymous, signed), $"{name} received {first} and {second}");
                Require(row.Issues.SequenceEqual(reason == null ? [] : [reason]), $"{name} issues {string.Join(", ", row.Issues)}");
                if (reason != null)
                {
                    Require(row.Selection == Selection.Unresolved, $"{name} must not name a selected policy");
                    RequireOmitted(name, row);
                }
                results.Add(new(name, $"{(reason == null ? "Not visible to the reader" : $"Review ({reason})")}, " +
                    $"anonymous {first}, signed {second}"));
            }
        }

        await Live("Short circuit skips the fallback policy", "GET /open", "ShortCircuit", 200, 200,
            new(true, app => app.MapGet("/open", Open).ShortCircuit()));
        await Live("Global MVC authorize filter", "GET /api/profile/info", "AuthorizationFilter", 401, 403,
            new(false, mvc: o => o.Filters.Add(new AuthorizeFilter("write"))));
        await Live("Custom MVC authorization filter", "GET /api/profile/info", "AuthorizationFilter", 403, 403,
            new(false, mvc: o => o.Filters.Add<RejectAll>()));
        await Live("Endpoint filter rejects every caller", "GET /filtered", null, 401, 401,
            new(false, app => app.MapGet("/filtered", Open).AddEndpointFilter((_, _) =>
                ValueTask.FromResult<object?>(TypedResults.Unauthorized()))));

        await using (var app = new Harness(true, app =>
        {
            app.MapGet("/lambda", () => "ok");
            app.MapGet("/hosted", Open).RequireHost("admin.example");
            app.MapHealthChecks("/health");
        }))
        {
            var rows = await EndpointReader.Read(app.Routes, app.Provider);
            string[] Issues(string key) => rows.Single(x => x.Route.Key == key).Issues;
            Require(Issues("GET /lambda") is ["GeneratedHandler"], "lambda handler");
            results.Add(new("Lambda handler", "Review (GeneratedHandler)"));
            Require(Issues("GET /hosted") is ["HostConstraint"], "host constraint");
            results.Add(new("Route limited to one host", "Review (HostConstraint)"));
            var (partial, omitted) = Projection.Create(rows, source);
            var report = Wire.Inspect(partial);
            Require(report.Quality == Quality.Review && report.Issues is [{ Code: "Partial" }] &&
                omitted.Select(x => x.Key).SequenceEqual(["* /health", "GET /hosted", "GET /lambda"]) &&
                partial.Facts.SequenceEqual(Projection.Create(baseline, source).Graph.Facts), "partial export");
            results.Add(new("Incomplete endpoints beside complete ones",
                $"Review (Partial), {baseline.Length} exported and {omitted.Length} named as omitted"));
        }

        var suppressed = await EndpointReader.Read([Test("/out", metadata: [new SuppressMatchingMetadata()]),
            Test("/in")], provider);
        Require(suppressed is [{ Route.Pattern: "/in" }], "inbound routes only");
        results.Add(new("Outbound-only route", "Excluded from inbound inventory"));
        var mixed = await EndpointReader.Read([Test("/mix", metadata:
            [new AuthorizeAttribute(), new AuthorizeAttribute("read")])], provider);
        Require(mixed is [{ Route.DefaultUsed: true, Route.FallbackUsed: false, Route.Rules.Length: 2,
            Selection: Selection.Explicit }], "combined default and named policies");
        results.Add(new("Unnamed and named rules", "Retained both inputs"));
        try
        {
            await EndpointReader.Read([new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(), "opaque")], provider);
            throw new InvalidOperationException("Dropped an opaque endpoint");
        }
        catch (InvalidDataException)
        {
            results.Add(new("Missing route template", "Rejected"));
        }
        var reversed = await EndpointReader.Read(host.Routes.Reverse(), provider);
        Require(Wire.Write(reversed) == Wire.Write(baseline), "data source order");
        results.Add(new("Reversed endpoint order", "Identical inventory"));

        foreach (var (name, original, changed) in new[]
        {
            ("Changed parent group policy", "RequireAuthorization(\"tenant\")", "RequireAuthorization(\"read\")"),
            ("Changed controller prefix", "api/invoices", "api/other"),
            ("Missing anonymous attribute", "[AllowAnonymous]", "")
        })
        {
            var altered = new FixtureSource(code.ReplaceLineEndings("\n").Replace(original, changed, StringComparison.Ordinal));
            try
            {
                Projection.Create(baseline, altered);
                throw new InvalidOperationException($"Accepted stale source for {name}");
            }
            catch (InvalidDataException)
            {
                results.Add(new(name, "Rejected stale source"));
            }
        }
        return results.ToArray();
    }
}
