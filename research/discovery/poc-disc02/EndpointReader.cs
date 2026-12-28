using Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using System.Reflection;

// No source code, request, fixture name or expected policy is needed to read the final endpoint table.
public static class EndpointReader
{
    public static async Task<Entry[]> Read(IEnumerable<Endpoint> endpoints, IAuthorizationPolicyProvider provider)
    {
        var rows = new List<(Observation Value, string Shape)>();
        foreach (var endpoint in endpoints)
        {
            if (endpoint.Metadata.GetMetadata<ISuppressMatchingMetadata>()?.SuppressMatching == true) continue;
            if (endpoint is not RouteEndpoint route || route.RoutePattern.RawText is not { } raw)
                throw new InvalidDataException("Cannot inventory an endpoint without a route template");

            var metadata = route.Metadata;
            var controller = metadata.GetMetadata<ControllerActionDescriptor>();
            var handler = controller?.MethodInfo ?? metadata.GetMetadata<MethodInfo>();
            var rules = metadata.GetOrderedMetadata<IAuthorizeData>();
            var inline = metadata.GetOrderedMetadata<AuthorizationPolicy>();
            var trace = new ProviderTrace(provider);
            try
            {
                await AuthorizationPolicy.CombineAsync(trace, rules, inline);
            }
            catch (InvalidOperationException) when (trace.Missing != null)
            {
                // Retain a broken policy reference even when AllowAnonymous is also present.
            }
            var methods = metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
            var shape = Shape(route.RoutePattern);
            foreach (var method in methods is { Count: > 0 } ? methods : new[] { "*" })
            {
                var row = new Observation(method.ToUpperInvariant(), "/" + raw.TrimStart('/'),
                    handler == null ? null : $"{handler.DeclaringType?.FullName}.{handler.Name}",
                    controller != null, rules.Select(x => new Rule(x.Policy, x.Roles, x.AuthenticationSchemes)).ToArray(),
                    metadata.GetMetadata<IAllowAnonymous>() != null, inline.Count != 0,
                    metadata.GetMetadata<IAuthorizationRequirementData>() != null, trace.UsedDefault,
                    trace.UsedFallback, trace.Missing);
                rows.Add((row, shape));
            }
        }
        return rows.Select(item => Inventory.Describe(item.Value, rows.Count(other =>
                (item.Value.Method == other.Value.Method || item.Value.Method == "*" || other.Value.Method == "*")
                && string.Equals(item.Shape, other.Shape, StringComparison.OrdinalIgnoreCase)) > 1))
            .OrderBy(e => e.Route.Key, StringComparer.Ordinal)
            .ThenBy(e => e.Route.Handler, StringComparer.Ordinal).ToArray();
    }

    // Parameter names do not disambiguate a route. This conservative check is not a route matcher.
    private static string Shape(RoutePattern pattern) => string.Join("/", pattern.PathSegments.Select(segment =>
        string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternParameterPart p => $"{{{(p.IsCatchAll ? "*" : "")}:{string.Join(":", p.ParameterPolicies.Select(x => x.Content))}{(p.IsOptional ? "?" : "")}}}",
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            _ => throw new InvalidDataException("Unknown route part")
        }))));

    private sealed class ProviderTrace(IAuthorizationPolicyProvider inner) : IAuthorizationPolicyProvider
    {
        public string? Missing { get; private set; }
        public bool UsedDefault { get; private set; }
        public bool UsedFallback { get; private set; }

        public async Task<AuthorizationPolicy?> GetPolicyAsync(string name)
        {
            var value = await inner.GetPolicyAsync(name);
            if (value == null) Missing = name;
            return value;
        }

        public Task<AuthorizationPolicy> GetDefaultPolicyAsync()
        {
            UsedDefault = true;
            return inner.GetDefaultPolicyAsync();
        }

        public async Task<AuthorizationPolicy?> GetFallbackPolicyAsync()
        {
            var value = await inner.GetFallbackPolicyAsync();
            UsedFallback = value != null;
            return value;
        }
    }
}
