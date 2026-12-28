using AuthenticationBoundary;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using AuthenticationReader = AuthenticationBoundary.AspNetCore.Inspector;

namespace AuthorizationCoverage.AspNetCore;

public static class Inspector
{
    public static async Task<Report> InspectAsync(WebApplication app) =>
        Coverage.Evaluate(await DiscoverAsync(app));

    public static async Task<Snapshot> DiscoverAsync(WebApplication app)
    {
        // IAM01 resolves schemes and checks for replaced middleware services. Retain all its findings.
        var auth = await AuthenticationReader.InspectAsync(app);
        if (auth.Endpoints.Length == 0) return new([], auth.Issues);
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var provider = services.GetService<IAuthorizationPolicyProvider>();
        var unknown = Customizations(services);
        var inbound = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>().Where(e => e.Metadata.GetMetadata<ISuppressMatchingMetadata>()?.SuppressMatching != true)
            .ToArray();
        var rows = new List<Evidence>();
        foreach (var input in auth.Endpoints)
        {
            var route = input.Route;
            var parts = route.Endpoint.Split(' ', 2);
            var issues = input.Findings.Select(x => x.Code).Concat(unknown).Distinct().ToList();
            var matches = inbound.Where(e => "/" + e.RoutePattern.RawText?.TrimStart('/') == parts[1] &&
                Matches(e, parts[0])).ToArray();
            string[] names = [];
            Requirement[] requirements = [];
            if (matches.Length != 1) issues.Add("AmbiguousEndpoint");
            else
            {
                var metadata = matches[0].Metadata;
                var rules = metadata.GetOrderedMetadata<IAuthorizeData>();
                names = rules.Select(r => r.Policy).OfType<string>().ToArray();
                if (route.Policy != Source.Unresolved && provider is DefaultAuthorizationPolicyProvider)
                {
                    var policy = await AuthorizationPolicy.CombineAsync(provider, rules,
                        metadata.GetOrderedMetadata<AuthorizationPolicy>());
                    requirements = policy?.Requirements.Select(Describe).ToArray() ?? [];
                    if ((policy == null) != (route.Policy == Source.None)) issues.Add("InconsistentPolicy");
                }
                else if (route.Policy != Source.None) issues.Add("UnresolvedPolicy");
            }
            rows.Add(new(parts[0], parts[1], route.Policy, route.Anonymous, names, requirements,
                input.Verdict, issues.ToArray()));
        }
        return new(rows.ToArray(), auth.Issues);
    }

    private static bool Matches(RouteEndpoint endpoint, string method)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
        return methods is { Count: > 0 } ? methods.Contains(method, StringComparer.OrdinalIgnoreCase) : method == "*";
    }

    private static string[] Customizations(IServiceProvider services)
    {
        try
        {
            var issues = new List<string>();
            if (services.GetServices<IAuthorizationHandler>().Any(h => ChecksClaimsOrRoles(h.GetType())))
                issues.Add("CustomAuthorizationHandler");
            if (services.GetServices<IClaimsTransformation>().Any(t => t.GetType() != typeof(NoopClaimsTransformation)))
                issues.Add("ClaimsTransformation");
            return issues.ToArray();
        }
        catch (Exception) { return ["UnresolvedSecurityService"]; }
    }

    // A typed handler for claims or roles can change permission checks without changing authentication.
    // A handler for the application's own requirement never receives them. That requirement is reported as unknown.
    private static bool ChecksClaimsOrRoles(Type type)
    {
        if (type == typeof(PassThroughAuthorizationHandler)) return false;
        for (var current = type; current != null; current = current.BaseType)
        {
            if (!current.IsGenericType) continue;
            var definition = current.GetGenericTypeDefinition();
            if (definition != typeof(AuthorizationHandler<>) && definition != typeof(AuthorizationHandler<,>)) continue;
            var requirement = current.GetGenericArguments()[0];
            return requirement.IsAssignableFrom(typeof(ClaimsAuthorizationRequirement)) ||
                requirement.IsAssignableFrom(typeof(RolesAuthorizationRequirement));
        }
        return true;
    }

    private static Requirement Describe(IAuthorizationRequirement requirement)
    {
        static string[] Values(IEnumerable<string>? values) => values?.Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray() ?? [];
        var type = requirement.GetType();
        if (type == typeof(DenyAnonymousAuthorizationRequirement)) return new(Check.Identity, []);
        if (type == typeof(RolesAuthorizationRequirement))
            return new(Check.Role, Values(((RolesAuthorizationRequirement)requirement).AllowedRoles));
        if (type == typeof(ClaimsAuthorizationRequirement))
        {
            var claim = (ClaimsAuthorizationRequirement)requirement;
            // ASP.NET Core ignores case in the claim type and respects it in the value.
            return string.Equals(claim.ClaimType, "permission", StringComparison.OrdinalIgnoreCase)
                ? new(Check.Permission, Values(claim.AllowedValues)) : new(Check.OtherClaim, []);
        }
        return new(Check.Unknown, []);
    }
}
