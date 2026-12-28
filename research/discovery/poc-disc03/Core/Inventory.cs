namespace Realms;

public enum TypeOfItem { Client, ClientScope, RealmRole, ClientRole }
public enum Relation { DefaultScope, OptionalScope, CompositeMember, RoleScope }
public sealed record Key(TypeOfItem Kind, string Name, string? Client = null);
public sealed record Item(Key Key, string Pointer, string? Protocol = null, bool? Enabled = null,
    bool? PublicClient = null, bool? FullScopeAllowed = null);
public sealed record Link(Key From, Relation Relation, Key To, string Pointer);
// UnreadSettings counts configuration keys the reader does not model. It never holds their names or values.
public sealed record Mapper(Key Owner, string Name, string? Protocol, string Type, string? Client, string? Claim,
    string? RolePrefix, string? JsonType, bool? AccessToken, bool? IdToken, bool? UserInfo, bool? Introspection,
    bool? Lightweight, bool? Multivalued, int UnreadSettings, string Pointer);
public sealed record Inventory(string Realm, bool? Enabled, Key? DefaultRole, Item[] Items, Link[] Links,
    Mapper[] Mappers, string[] Gaps);

public enum Quality { Complete, Review, CheckFailed }
public sealed record Issue(Quality Level, string Code, int Count);
public static class Assessment
{
    public static Quality Level(Issue[] issues) => issues.Any(i => i.Level == Quality.CheckFailed)
        ? Quality.CheckFailed : issues.Length == 0 ? Quality.Complete : Quality.Review;

    public static Issue[] Check(Inventory data)
    {
        var keys = data.Items.Select(i => i.Key).ToArray();
        var scopes = data.Links.Where(l => l.Relation is Relation.DefaultScope or Relation.OptionalScope).ToArray();
        var oidc = data.Mappers.Where(m => m.Protocol is null or Oidc).ToArray();
        Issue?[] checks = [
            Found(Quality.Review, "IncompleteExport", data.Gaps.Length + (data.Enabled == null ? 1 : 0)),
            Found(Quality.Review, "EmptyInventory", keys.Length == 0 ? 1 : 0),
            Found(Quality.CheckFailed, "DuplicateIdentity", keys.Length - keys.Distinct().Count()),
            Found(Quality.CheckFailed, "RepeatedMapping",
                data.Links.Length - data.Links.Select(l => (l.From, l.Relation, l.To)).Distinct().Count()),
            Found(Quality.CheckFailed, "DuplicateMapper",
                data.Mappers.Length - data.Mappers.Select(m => (m.Owner, m.Name)).Distinct().Count()),
            Found(Quality.CheckFailed, "ConflictingScopes",
                scopes.Length - scopes.Select(l => (l.From, l.To)).Distinct().Count()),
            Found(Quality.Review, "UnsupportedProtocol", data.Items.Count(i =>
                i.Key.Kind is TypeOfItem.Client or TypeOfItem.ClientScope && i.Protocol != Oidc)),
            Found(Quality.Review, "IncompleteClient", data.Items.Count(i => i.Key.Kind == TypeOfItem.Client &&
                (i.Enabled == null || i.FullScopeAllowed == null || i.PublicClient == null))),
            Found(Quality.Review, "UnknownRoleOwner", keys.Count(k => k.Kind == TypeOfItem.ClientRole &&
                !keys.Any(c => c.Kind == TypeOfItem.Client && c.Name == k.Client))),
            Found(Quality.Review, "UnknownDefaultRole",
                data.DefaultRole is { } role && !keys.Any(k => k == role) ? 1 : 0),
            Found(Quality.Review, "DanglingMapping",
                data.Links.Count(l => !keys.Any(k => k == l.From) || !keys.Any(k => k == l.To))),
            Found(Quality.Review, "UnknownMapperClient", data.Mappers.Count(m => m.Client != null &&
                !keys.Any(k => k.Kind == TypeOfItem.Client && k.Name == m.Client))),
            Found(Quality.Review, "UnsupportedMapperProtocol", data.Mappers.Length - oidc.Length),
            Found(Quality.Review, "UnsupportedMapper", oidc.Count(m => !Supported(m))),
            Found(Quality.Review, "UnknownMapperSetting", oidc.Count(m => Supported(m) && m.UnreadSettings != 0)),
            // Keycloak accepts a cycle and still issues tokens, so this needs a reader, not a failure.
            Found(Quality.Review, "CompositeCycle", Cyclic(data.Links))
        ];
        return checks.OfType<Issue>().ToArray();
    }

    private const string Oidc = "openid-connect";
    private static Issue? Found(Quality level, string code, int count) => count == 0 ? null : new(level, code, count);

    private static bool Supported(Mapper m) => m.AccessToken != null && m.IdToken != null && m.Type switch
    {
        "oidc-audience-mapper" => m.Client != null,
        "oidc-usermodel-client-role-mapper" => m.Client != null && m.Claim != null && m.Multivalued != null,
        "oidc-usermodel-realm-role-mapper" => m.Claim != null && m.Multivalued != null,
        _ => false
    };

    // Drop links that lead out of the graph or start from a role nothing includes.
    // The links left over are on a cycle or between two cycles.
    private static int Cyclic(Link[] links)
    {
        var edges = links.Where(l => l.Relation == Relation.CompositeMember).ToArray();
        while (edges.Length > 0)
        {
            var next = edges.Where(l => edges.Any(e => e.From == l.To) && edges.Any(e => e.To == l.From)).ToArray();
            if (next.Length == edges.Length) return edges.Length;
            edges = next;
        }
        return 0;
    }
}
