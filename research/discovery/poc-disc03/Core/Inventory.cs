namespace Realms;

public enum TypeOfItem { Client, ClientScope, RealmRole, ClientRole }
public enum Relation { DefaultScope, OptionalScope, CompositeMember, RoleScope }
public sealed record Key(TypeOfItem Kind, string Name, string? Client = null);
public sealed record Item(Key Key, string Pointer, string? Protocol = null, bool? Enabled = null,
    bool? PublicClient = null, bool? FullScopeAllowed = null);
public sealed record Link(Key From, Relation Relation, Key To, string Pointer);
public sealed record Mapper(Key Owner, string Name, string Type, string? Client, string? Claim,
    bool? AccessToken, bool? IdToken, bool? Multivalued, string Pointer);
public sealed record Inventory(string Realm, bool? Enabled, Item[] Items, Link[] Links, Mapper[] Mappers, string[] Gaps);

public enum Quality { Complete, Review, CheckFailed }
public sealed record Issue(Quality Level, string Code);
public static class Assessment
{
    public static Quality Level(Issue[] issues) => issues.Any(i => i.Level == Quality.CheckFailed)
        ? Quality.CheckFailed : issues.Length == 0 ? Quality.Complete : Quality.Review;

    public static Issue[] Check(Inventory data)
    {
        var keys = data.Items.Select(i => i.Key).ToArray();
        var scopes = data.Links.Where(l => l.Relation is Relation.DefaultScope or Relation.OptionalScope).ToArray();
        Issue?[] checks = [
            data.Gaps.Length != 0 || data.Enabled == null ? new(Quality.Review, "IncompleteExport") : null,
            keys.Length == 0 ? new(Quality.Review, "EmptyInventory") : null,
            keys.Distinct().Count() != keys.Length ? new(Quality.CheckFailed, "DuplicateIdentity") : null,
            data.Links.Select(l => (l.From, l.Relation, l.To)).Distinct().Count() != data.Links.Length
                ? new(Quality.CheckFailed, "RepeatedMapping") : null,
            data.Mappers.Select(m => (m.Owner, m.Name)).Distinct().Count() != data.Mappers.Length
                ? new(Quality.CheckFailed, "DuplicateMapper") : null,
            scopes.Select(l => (l.From, l.To)).Distinct().Count() != scopes.Length
                ? new(Quality.CheckFailed, "ConflictingScopes") : null,
            data.Items.Any(i => i.Key.Kind is TypeOfItem.Client or TypeOfItem.ClientScope && i.Protocol != "openid-connect")
                ? new(Quality.Review, "UnsupportedProtocol") : null,
            data.Items.Any(i => i.Key.Kind == TypeOfItem.Client &&
                (i.Enabled == null || i.FullScopeAllowed == null || i.PublicClient == null))
                ? new(Quality.Review, "IncompleteClient") : null,
            keys.Any(k => k.Kind == TypeOfItem.ClientRole && !keys.Any(c =>
                c.Kind == TypeOfItem.Client && c.Name == k.Client)) ? new(Quality.Review, "UnknownRoleOwner") : null,
            data.Links.Any(l => !keys.Any(k => k == l.From) || !keys.Any(k => k == l.To))
                ? new(Quality.Review, "DanglingMapping") : null,
            data.Mappers.Any(m => m.Client != null && !keys.Any(k => k.Kind == TypeOfItem.Client && k.Name == m.Client))
                ? new(Quality.Review, "UnknownMapperClient") : null,
            data.Mappers.Any(m => !Supported(m)) ? new(Quality.Review, "UnsupportedMapper") : null,
            Cyclic(data.Links) ? new(Quality.CheckFailed, "CompositeCycle") : null
        ];
        return checks.OfType<Issue>().ToArray();
    }

    private static bool Supported(Mapper m) => m.AccessToken != null && m.IdToken != null && m.Type switch
    {
        "oidc-audience-mapper" => m.Client != null,
        "oidc-usermodel-client-role-mapper" => m.Client != null && m.Claim != null && m.Multivalued != null,
        "oidc-usermodel-realm-role-mapper" => m.Claim != null && m.Multivalued != null,
        _ => false
    };

    // Peel leaves until there are no edges left or every remaining target has an outgoing edge.
    private static bool Cyclic(Link[] links)
    {
        var edges = links.Where(l => l.Relation == Relation.CompositeMember).ToArray();
        while (edges.Length > 0)
        {
            var next = edges.Where(l => edges.Any(e => e.From == l.To)).ToArray();
            if (next.Length == edges.Length) return true;
            edges = next;
        }
        return false;
    }
}
