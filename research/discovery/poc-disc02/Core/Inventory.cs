namespace Endpoints;

// Materialized data only. Authorization decisions are made by the running ASP.NET Core pipeline.
public enum Selection { None, Default, Fallback, Explicit, Unresolved }
public sealed record Rule(string? Policy, string? Roles, string? Schemes);
public sealed record Observation(string Method, string Pattern, string? Handler, bool Controller,
    Rule[] Rules, bool Anonymous, bool Inline, bool Custom, bool DefaultUsed, bool FallbackUsed,
    string? MissingPolicy, string[] Filters, string[] Hosts, bool ShortCircuit, bool GeneratedHandler)
{
    public string Key => $"{Method} {Pattern}";
}

public sealed record Entry(Observation Route, Selection Selection, string[] Issues);
public static class Inventory
{
    // A short-circuited route never reaches the authorization middleware, and an MVC filter adds a rule
    // the provider does not see. Naming the provider's choice for either would suggest false protection.
    // Anonymous access bypasses enforcement, but does not erase the policy chosen by the provider.
    public static Entry Describe(Observation route, bool collision)
    {
        var selection = route.MissingPolicy != null || route.Custom || route.ShortCircuit || route.Filters.Length != 0
            ? Selection.Unresolved :
            route.FallbackUsed ? Selection.Fallback :
            route.Inline || route.Rules.Any(rule => !string.IsNullOrWhiteSpace(rule.Policy)
                || !string.IsNullOrWhiteSpace(rule.Roles)) ? Selection.Explicit :
            route.DefaultUsed ? Selection.Default : Selection.None;

        string?[] reasons = [
            route.Method == "*" ? "UnboundedMethod" : null,
            route.Handler == null ? "MissingHandler" : null,
            collision ? "DuplicateRoute" : null,
            route.MissingPolicy != null ? "MissingPolicy" : null,
            route.Inline ? "InlinePolicy" : null,
            route.Custom ? "RequirementData" : null,
            route.Rules.Any(r => r.Roles != null) ? "Roles" : null,
            route.Rules.Any(r => r.Schemes != null) ? "Schemes" : null,
            route.ShortCircuit ? "ShortCircuit" : null,
            route.Filters.Length != 0 ? "AuthorizationFilter" : null,
            route.Hosts.Length != 0 ? "HostConstraint" : null,
            route.GeneratedHandler ? "GeneratedHandler" : null
        ];
        return new(route, selection, reasons.OfType<string>().ToArray());
    }
}
