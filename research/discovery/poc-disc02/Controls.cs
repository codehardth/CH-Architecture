using Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using static Checks;

public static class Controls
{
    private sealed class Extra : IAuthorizationRequirementData
    {
        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new DenyAnonymousAuthorizationRequirement()];
    }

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
        async Task<Entry> Review(string name, string reason, Endpoint endpoint)
        {
            var row = (await EndpointReader.Read([endpoint], provider)).Single();
            Require(row.Issues.SequenceEqual([reason]), name);
            try
            {
                Projection.Create([row], source);
                throw new InvalidOperationException($"Projected incomplete evidence for {name}");
            }
            catch (IncompleteEvidence)
            {
                results.Add(new(name, $"Review ({reason})"));
            }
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
