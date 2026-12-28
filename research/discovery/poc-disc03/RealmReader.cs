using Realms;
using System.Text.Json;
using static Realms.TypeOfItem;

// Only materialize fields used by the inventory. Never copy user records, credentials,
// arbitrary attributes, mapper config values outside Settings, component config or generated IDs.
public sealed class RealmReader
{
    private readonly List<Item> items = [];
    private readonly List<Link> links = [];
    private readonly List<Mapper> mappers = [];
    private readonly List<string> gaps = [];
    private RealmReader() { }

    private static readonly string[] Settings = ["access.token.claim", "id.token.claim", "userinfo.token.claim",
        "introspection.token.claim", "lightweight.claim"];
    private static readonly string[] RoleSettings = ["claim.name", "multivalued", "jsonType.label"];
    private static string[] Known(string type) => type switch
    {
        "oidc-audience-mapper" => [.. Settings, "included.client.audience"],
        "oidc-usermodel-client-role-mapper" => [.. Settings, .. RoleSettings, "usermodel.clientRoleMapping.clientId",
            "usermodel.clientRoleMapping.rolePrefix"],
        "oidc-usermodel-realm-role-mapper" => [.. Settings, .. RoleSettings, "usermodel.realmRoleMapping.rolePrefix"],
        _ => Settings
    };

    private static string Escape(string token) => token.Replace("~", "~0").Replace("/", "~1");
    private static string Valid(string? s) => !string.IsNullOrWhiteSpace(s) && s == s.Trim()
        && !s.Any(char.IsControl) ? s : throw new InvalidDataException();
    private static string Name(JsonElement e, string field) => Valid(e.GetProperty(field).GetString());
    private static string? Optional(JsonElement e, string field) =>
        e.TryGetProperty(field, out var v) ? Valid(v.GetString()) : null;
    private static bool? Flag(JsonElement e, string field) =>
        e.TryGetProperty(field, out var v) ? v.GetBoolean() : null;
    private static bool? Switch(JsonElement e, string field) =>
        Optional(e, field) switch { "true" => true, "false" => false, null => null, _ => throw new InvalidDataException() };
    private static Key Role(string? client, string name) => new(client == null ? RealmRole : ClientRole, name, client);

    private JsonElement[] Array(JsonElement obj, string field, bool expected = false)
    {
        if (obj.TryGetProperty(field, out var value)) return value.EnumerateArray().ToArray();
        if (expected) gaps.Add(field);
        return [];
    }

    public static Inventory Read(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 48 });
        return new RealmReader().Collect(doc.RootElement);
    }

    private Inventory Collect(JsonElement root)
    {
        var realm = Name(root, "realm");
        foreach (var (index, client) in Array(root, "clients", true).Index())
        {
            var key = new Key(Client, Name(client, "clientId"));
            var at = $"/clients/{index}";
            items.Add(new(key, at + "/clientId", Optional(client, "protocol"), Flag(client, "enabled"),
                Flag(client, "publicClient"), Flag(client, "fullScopeAllowed")));
            foreach (var (field, kind) in new[] { ("defaultClientScopes", Relation.DefaultScope),
                ("optionalClientScopes", Relation.OptionalScope) })
            {
                foreach (var (n, scope) in Array(client, field, true).Index())
                    links.Add(new(key, kind, new(ClientScope, Valid(scope.GetString())), $"{at}/{field}/{n}"));
            }
            Mappers(key, client, at);
        }
        foreach (var (n, scope) in Array(root, "clientScopes", true).Index())
        {
            var key = new Key(ClientScope, Name(scope, "name"));
            var at = $"/clientScopes/{n}";
            items.Add(new(key, at + "/name", Optional(scope, "protocol")));
            Mappers(key, scope, at);
        }
        if (root.TryGetProperty("roles", out var roles))
        {
            Roles(null, Array(roles, "realm", true), "/roles/realm");
            if (roles.TryGetProperty("client", out var byClient))
                foreach (var entry in byClient.EnumerateObject())
                    Roles(Valid(entry.Name), entry.Value.EnumerateArray().ToArray(), "/roles/client/" + Escape(entry.Name));
            else gaps.Add("roles.client");
        }
        else gaps.Add("roles");

        Mappings(null, Array(root, "scopeMappings", true), "/scopeMappings");
        if (root.TryGetProperty("clientScopeMappings", out var mappings))
            foreach (var entry in mappings.EnumerateObject())
                Mappings(Valid(entry.Name), entry.Value.EnumerateArray().ToArray(), "/clientScopeMappings/" + Escape(entry.Name));
        else gaps.Add("clientScopeMappings");
        // Every new user receives this role and its members.
        Key? defaultRole = null;
        if (root.TryGetProperty("defaultRole", out var assigned)) defaultRole = Role(null, Name(assigned, "name"));
        else gaps.Add("defaultRole");
        return new(realm, Flag(root, "enabled"), defaultRole, items.ToArray(), links.ToArray(), mappers.ToArray(),
            gaps.Order(StringComparer.Ordinal).ToArray());
    }

    private void Roles(string? owner, JsonElement[] roles, string path)
    {
        foreach (var (n, role) in roles.Index())
        {
            var key = Role(owner, Name(role, "name"));
            var at = $"{path}/{n}";
            items.Add(new(key, at + "/name"));
            var before = links.Count;
            if (role.TryGetProperty("composites", out var members))
            {
                foreach (var (j, member) in Array(members, "realm").Index())
                    links.Add(new(key, Relation.CompositeMember, Role(null, Valid(member.GetString())),
                        $"{at}/composites/realm/{j}"));
                if (members.TryGetProperty("client", out var clients))
                    foreach (var entry in clients.EnumerateObject())
                        foreach (var (j, member) in entry.Value.EnumerateArray().Index())
                            links.Add(new(key, Relation.CompositeMember, Role(Valid(entry.Name), Valid(member.GetString())),
                                $"{at}/composites/client/{Escape(entry.Name)}/{j}"));
            }
            var composite = Flag(role, "composite");
            if (composite == true && before == links.Count) gaps.Add("composites");
            if (composite == false && before != links.Count) throw new InvalidDataException();
        }
    }

    private void Mappings(string? roleOwner, JsonElement[] rows, string path)
    {
        foreach (var (n, row) in rows.Index())
        {
            var key = (Optional(row, "client"), Optional(row, "clientScope")) switch
            {
                ({ } client, null) => new Key(Client, client),
                (null, { } scope) => new Key(ClientScope, scope),
                _ => throw new InvalidDataException()
            };
            var roles = Array(row, "roles", true);
            if (roles.Length == 0) gaps.Add("mapping.roles");
            foreach (var (j, role) in roles.Index())
                links.Add(new(key, Relation.RoleScope, Role(roleOwner, Valid(role.GetString())), $"{path}/{n}/roles/{j}"));
        }
    }

    private void Mappers(Key owner, JsonElement obj, string at)
    {
        foreach (var (n, row) in Array(obj, "protocolMappers").Index())
        {
            var type = Name(row, "protocolMapper");
            var protocol = Optional(row, "protocol");
            if (protocol == null) gaps.Add("mapper.protocol");
            var hasConfig = row.TryGetProperty("config", out var config);
            string? Text(string field) => hasConfig ? Optional(config, field) : null;
            bool? Setting(string field) => hasConfig ? Switch(config, field) : null;
            var role = type is "oidc-usermodel-client-role-mapper" or "oidc-usermodel-realm-role-mapper";
            var (client, prefix) = type switch
            {
                "oidc-audience-mapper" => (Text("included.client.audience"), null),
                "oidc-usermodel-client-role-mapper" => (Text("usermodel.clientRoleMapping.clientId"),
                    Text("usermodel.clientRoleMapping.rolePrefix")),
                "oidc-usermodel-realm-role-mapper" => (null, Text("usermodel.realmRoleMapping.rolePrefix")),
                _ => ((string?)null, (string?)null)
            };
            var known = Known(type);
            var unread = hasConfig ? config.EnumerateObject().Count(p => !known.Contains(p.Name)) : 0;
            mappers.Add(new(owner, Name(row, "name"), protocol, type, client, role ? Text("claim.name") : null, prefix,
                role ? Text("jsonType.label") : null, Setting("access.token.claim"), Setting("id.token.claim"),
                Setting("userinfo.token.claim"), Setting("introspection.token.claim"), Setting("lightweight.claim"),
                role ? Setting("multivalued") : null, unread, $"{at}/protocolMappers/{n}/name"));
        }
    }
}
