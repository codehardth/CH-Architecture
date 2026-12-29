using Realms;

namespace Grants;

public sealed record Prediction(bool Accepted, string[] Permissions, string[] Nested);
public static class Projection
{
    // A finite graph, expanding both assigned roles and the client's role scope.
    public static Key[] Expand(Link[] links, Key[] seeds)
    {
        var known = seeds.Distinct().ToArray();
        while (true)
        {
            var more = links.Where(l => l.Relation == Relation.CompositeMember && known.Any(k => k == l.From))
                .Select(l => l.To);
            var next = known.Concat(more).Distinct().ToArray();
            if (next.Length == known.Length) return known;
            known = next;
        }
    }

    // Only the fixture's two direct access-token mappers and restricted client scope.
    public static Prediction Predict(Inventory data, Key client, Key[] assigned)
    {
        var mappers = data.Mappers.Where(m => m.Owner == client).ToArray();
        var allowed = Expand(data.Links, data.Links.Where(l => l.From == client && l.Relation == Relation.RoleScope)
            .Select(l => l.To).ToArray());
        var accepted = mappers.Any(m => m.Type == "oidc-audience-mapper" && m.Client == "ch-orders" && m.AccessToken == true);
        var roles = Expand(data.Links, assigned);
        string[] Claim(string path) => roles.Where(k => accepted && k.Kind == TypeOfItem.ClientRole &&
            allowed.Any(x => x == k) && mappers.Any(m => m.Type == "oidc-usermodel-client-role-mapper" &&
                m.Claim == path && m.Client == k.Client && m.AccessToken == true))
            .Select(k => k.Name).Distinct().Order(StringComparer.Ordinal).ToArray();
        return new(accepted, Claim("permission"), Claim("orders_access.roles"));
    }

    public static string Finding(string[] intent, Prediction actual) =>
        !actual.Accepted ? "Rejected" :
        actual.Permissions.Any(x => !intent.Any(y => x == y)) ? "Excess" :
        intent.Any(x => !actual.Permissions.Any(y => x == y)) ? "Missing" : "Aligned";
}
