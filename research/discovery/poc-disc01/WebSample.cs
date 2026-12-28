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

    public static async Task<Fact[]> Collect()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("signed-in", p => p.RequireAuthenticatedUser())
            .AddPolicy("order.read", p => p.RequireRole("order.read"))
            .AddPolicy("order.write", p => p.RequireRole("order.write"));
        await using var app = builder.Build();
        var orders = app.MapGroup("/api").WithMetadata(new Resource("orders", Here())).RequireAuthorization("signed-in");
        orders.MapGet("/orders", ReadOrders).WithMetadata(Here()).RequireAuthorization("order.read");
        orders.MapPost("/orders", CreateOrder).WithMetadata(Here()).RequireAuthorization("order.write");
        orders.MapGet("/orders/status", Status).WithMetadata(Here()).AllowAnonymous();

        var graph = new Capture();
        var routes = (IEndpointRouteBuilder)app;
        foreach (var route in routes.DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>())
        {
            var metadata = route.Metadata;
            var at = At(metadata.GetMetadata<Site>()!);
            var group = metadata.GetMetadata<Resource>()!;
            var method = metadata.GetMetadata<MethodInfo>()!;
            var service = graph.Node(Kind.Service, "demo", "orders", at);
            foreach (var verb in metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods)
            {
                var endpoint = graph.Node(Kind.Endpoint, service.Name, $"{verb} {route.RoutePattern.RawText}", at);
                graph.Add(service, Relation.Exposes, endpoint, at);
                graph.Add(endpoint, Relation.HandledBy,
                    graph.Node(Kind.Handler, service.Name, $"{method.DeclaringType!.Name}.{method.Name}", at), at);
                graph.Add(endpoint, Relation.Targets,
                    graph.Node(Kind.Resource, service.Name, group.Name, At(group.Site)), At(group.Site));
                foreach (var auth in metadata.GetOrderedMetadata<IAuthorizeData>())
                {
                    var origin = auth.Policy == "signed-in" ? At(group.Site) : at;
                    graph.Add(endpoint, Relation.UsesPolicy,
                        graph.Node(Kind.Policy, service.Name, auth.Policy!, origin), origin);
                }
                if (metadata.GetMetadata<IAllowAnonymous>() != null)
                    graph.Add(endpoint, Relation.Anonymous, null, at);
            }
        }
        return graph.Facts;
    }

    private static string ReadOrders() => "orders";
    private static string CreateOrder() => "created";
    private static string Status() => "available";
}
