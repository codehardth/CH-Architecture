using Discovery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Runtime.CompilerServices;

// Build actual Minimal API descriptors without binding a port. Source locations are fixture annotations.
public static class WebSample
{
    public const string FileName = "research/discovery/poc-disc01/WebSample.cs";
    private sealed record Site(int Line);
    private sealed record Resource(string Name, Site Site);
    private static Site Here([CallerLineNumber] int line = 0) => new(line);
    private static Origin At(Site site) => new(Provider.AspNetCore, FileName, $"L{site.Line}", Confidence.Observed);

    public static Task<Fact[]> Collect() => Read(app =>
    {
        var orders = app.MapGroup("/api").WithMetadata(new Resource("orders", Here())).RequireAuthorization("signed-in");
        orders.MapGet("/orders", ReadOrders).WithMetadata(Here()).RequireAuthorization("order.read");
        orders.MapPost("/orders", CreateOrder).WithMetadata(Here()).RequireAuthorization("order.write");
        orders.MapGet("/orders/status", Status).WithMetadata(Here()).AllowAnonymous();
    });

    // A policy with no name and a route with no authorization metadata. Used by the model checks only.
    public static Task<Fact[]> CollectUnnamed() => Read(app =>
    {
        var jobs = app.MapGroup("/api").WithMetadata(new Resource("jobs", Here()));
        jobs.MapGet("/jobs", ReadOrders).WithMetadata(Here()).RequireAuthorization();
        jobs.MapPost("/jobs", CreateOrder).WithMetadata(Here());
    });

    private static async Task<Fact[]> Read(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("signed-in", p => p.RequireAuthenticatedUser())
            .AddPolicy("order.read", p => p.RequireRole("order.read"))
            .AddPolicy("order.write", p => p.RequireRole("order.write"));
        await using var app = builder.Build();
        map(app);

        var graph = new Capture();
        var routes = (IEndpointRouteBuilder)app;
        foreach (var route in routes.DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>())
        {
            var metadata = route.Metadata;
            var at = At(metadata.GetMetadata<Site>()!);
            var group = metadata.GetMetadata<Resource>()!;
            var method = metadata.GetMetadata<MethodInfo>()!;
            var rules = metadata.GetOrderedMetadata<IAuthorizeData>();
            var anonymous = metadata.GetMetadata<IAllowAnonymous>() != null;
            // Fail instead of recording less than the route requires.
            if (metadata.GetMetadata<AuthorizationPolicy>() != null || metadata.GetMetadata<IAuthorizationRequirementData>() != null ||
                rules.Any(r => r.Roles != null || r.AuthenticationSchemes != null))
                throw new NotSupportedException("Roles, schemes and inline policies are outside this sample");
            var service = graph.Node(Kind.Service, "demo", "orders", at);
            foreach (var verb in metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods)
            {
                var endpoint = graph.Node(Kind.Endpoint, service.Name, $"{verb} {route.RoutePattern.RawText}", at);
                graph.Add(service, Relation.Exposes, endpoint, at);
                graph.Add(endpoint, Relation.HandledBy,
                    graph.Node(Kind.Handler, service.Name, $"{method.DeclaringType!.Name}.{method.Name}", at), at);
                graph.Add(endpoint, Relation.Targets,
                    graph.Node(Kind.Resource, service.Name, group.Name, At(group.Site)), At(group.Site));
                foreach (var auth in rules)
                {
                    if (auth.Policy is not { } policy)
                    {
                        graph.Add(endpoint, Relation.UsesDefaultPolicy, null, at);
                        continue;
                    }
                    var origin = policy == "signed-in" ? At(group.Site) : at;
                    graph.Add(endpoint, Relation.UsesPolicy,
                        graph.Node(Kind.Policy, service.Name, policy, origin), origin);
                }
                if (anonymous) graph.Add(endpoint, Relation.Anonymous, null, at);
                if (rules.Count == 0 && !anonymous) graph.Add(endpoint, Relation.NoAuthorizationMetadata, null, at);
            }
        }
        return graph.Facts;
    }

    private static string ReadOrders() => "orders";
    private static string CreateOrder() => "created";
    private static string Status() => "available";
}
