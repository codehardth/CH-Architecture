using Realms;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Realms.TypeOfItem;

public static class Experiment
{
    private sealed record Test(string Case, string Result);
    private static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException($"Failed {label}");
    }

    private static void Locations(Inventory data, string json)
    {
        using var doc = JsonDocument.Parse(json);
        string Resolve(string path)
        {
            var node = doc.RootElement;
            foreach (var part in path[1..].Split('/'))
            {
                var token = part.Replace("~1", "/").Replace("~0", "~");
                node = node.ValueKind == JsonValueKind.Array ? node[int.Parse(token, System.Globalization.CultureInfo.InvariantCulture)]
                    : node.GetProperty(token);
            }
            return node.GetString()!;
        }
        Require(data.Items.All(i => Resolve(i.Pointer) == i.Key.Name), "item origins");
        Require(data.Links.All(l => Resolve(l.Pointer) == l.To.Name), "link origins");
        Require(data.Mappers.All(m => Resolve(m.Pointer) == m.Name), "mapper origins");
    }

    public static void Run(bool write)
    {
        var json = File.ReadAllText("fixtures/realm.json");
        var data = RealmReader.Read(json);
        var before = Wire.Write(data);
        var tests = new List<Test>();
        void Pass(string label, bool ok)
        {
            Require(ok, label);
            tests.Add(new(label, "Verified"));
        }
        Inventory Change(Action<JsonNode> change)
        {
            var obj = JsonNode.Parse(json)!;
            change(obj);
            return RealmReader.Read(obj.ToJsonString());
        }
        void Check(string label, Action<JsonNode> change, Quality expected, string code, int count = 1)
        {
            var altered = Change(change);
            var issues = Assessment.Check(altered);
            Require(Assessment.Level(issues) == expected && issues.Any(i => i.Code == code && i.Count == count), label);
            try
            {
                Projection.Roles(altered);
                throw new InvalidOperationException($"Incomplete projection for {label}");
            }
            catch (InvalidDataException)
            {
                tests.Add(new(label, $"{expected} ({code})"));
            }
        }

        var graph = Projection.Roles(data);
        var restored = Wire.Read<Graph>(Wire.Write(graph));
        var report = Wire.Inspect(restored);
        var items = data.Items;
        var links = data.Links;
        Pass("Application inventory", data is { Realm: "ch-disc03", Enabled: true, Items.Length: 13,
            Links.Length: 13, Mappers.Length: 3 } && Assessment.Check(data).Length == 0);
        Pass("Keycloak-only DISC01 graph", report is { Quality: Discovery.Quality.Complete,
            Expected: [Discovery.Provider.Keycloak], Entities: 11, Relations: 4 } &&
            graph.Facts.All(f => f.Relation != Discovery.Relation.Assigned));
        Pass("Same role name in realm and two clients", graph.Facts.Where(f => f.Relation == Discovery.Relation.Exists &&
            f.Subject is { Kind: Discovery.Kind.Role, Name: "order.read" }).Select(f => f.Subject.Scope).ToHashSet()
            .SetEquals(["ch-disc03", "ch-disc03/ch-orders", "ch-disc03/ch-billing"]));
        Pass("Disabled client and full-scope setting retained", items.Single(i => i.Key == new Key(Client, "ch-billing"))
            is { Enabled: false, FullScopeAllowed: true });
        Pass("Default and optional attachments", links.Count(l => l.Relation == Relation.OptionalScope) == 2 &&
            links.Single(l => l.Relation == Relation.DefaultScope) is { From.Name: "ch-web", To.Name: "ch-api" });
        Pass("Composite role crosses namespaces", links.Count(l => l.Relation == Relation.CompositeMember) == 5 &&
            links.Any(l => l.From == new Key(RealmRole, "supervisor") && l.To == new Key(ClientRole, "editor", "ch-orders")));
        Pass("Default role and its members", data.DefaultRole == new Key(RealmRole, "default-roles-ch-disc03") &&
            links.Any(l => l.From == data.DefaultRole && l.To == new Key(RealmRole, "staff")));
        Pass("Role scope owner and target are distinct", links.Count(l => l.Relation == Relation.RoleScope) == 5 &&
            links.Count(l => l.Relation == Relation.RoleScope && l.From == new Key(Client, "ch-web") && l.To.Name == "order.read") == 2 &&
            links.Any(l => l.From == new Key(ClientScope, "ch-api") && l.To == new Key(ClientRole, "order.write", "ch-orders")));
        Pass("Protocol mappers on both clients and scopes", data.Mappers.Any(m => m is
            { Owner.Kind: ClientScope, Claim: "orders_access.roles", Client: "ch-orders", AccessToken: true, IdToken: false }) &&
            data.Mappers.Any(m => m is { Owner.Kind: Client, Client: "ch-orders", Type: "oidc-audience-mapper" }) &&
            data.Mappers.Any(m => m is { Owner.Kind: ClientScope, Claim: "realm_access.roles" }));
        Locations(data, json);
        Pass("Every source pointer resolves to the recorded value", true);
        var escaped = json.Replace("ch-orders", "app~/B", StringComparison.Ordinal);
        var special = RealmReader.Read(escaped);
        Locations(special, escaped);
        Pass("Escaped JSON Pointers and client scopes", special.Items.Any(i => i.Pointer.Contains("app~0~1B")) &&
            Projection.Roles(special).Facts.Any(f => f.Subject.Scope == "ch-disc03/app~%2FB"));
        var swapped = Change(n =>
        {
            var clients = n["clients"]!.AsArray();
            var first = clients[0];
            clients.RemoveAt(0);
            clients.Add(first);
            clients[0]!["id"] = "generated-id";
        });
        Pass("Order and generated IDs change only provenance", Projection.Semantic(swapped) == Projection.Semantic(data)
            && Wire.Write(swapped) != before);
        var poison = Change(n =>
        {
            n["users"] = JsonNode.Parse("""[{"username":"canary","credentials":[{"value":"canary"}]}]""");
            n["clients"]![0]!["secret"] = "canary";
            n["components"] = JsonNode.Parse("""{"keys":[{"config":{"privateKey":["canary"]}}]}""");
            n["smtpServer"] = JsonNode.Parse("""{"password":"canary"}""");
        });
        Pass("Ignored confidential fields cannot change either output", Wire.Write(poison) == before &&
            Wire.Write(Projection.Roles(poison)) == Wire.Write(graph));
        void Setting(string label, int scope, string field, string value, Func<Mapper, bool> recorded)
        {
            var altered = Change(n => n["clientScopes"]![scope]!["protocolMappers"]![0]!["config"]![field] = value);
            Pass(label, Assessment.Check(altered).Length == 0 && altered.Mappers.Count(recorded) == 1 &&
                Projection.Semantic(altered) != Projection.Semantic(data));
        }
        Setting("Client role prefix is recorded", 0, "usermodel.clientRoleMapping.rolePrefix", "app-", m => m.RolePrefix == "app-");
        Setting("Realm role prefix is recorded", 1, "usermodel.realmRoleMapping.rolePrefix", "realm-", m => m.RolePrefix == "realm-");
        Setting("User info setting is recorded", 0, "userinfo.token.claim", "true", m => m.UserInfo == true);
        Setting("Introspection setting is recorded", 0, "introspection.token.claim", "false", m => m.Introspection == false);
        Setting("Lightweight token setting is recorded", 0, "lightweight.claim", "true", m => m.Lightweight == true);
        Setting("Claim JSON type is recorded", 0, "jsonType.label", "JSON", m => m.JsonType == "JSON");
        var slash = Projection.Roles(Change(n => n["realm"] = "ch/disc03"));
        Pass("A slash in the realm name cannot imitate a client scope", slash.Facts.Any(f =>
            f.Subject is { Kind: Discovery.Kind.Role, Name: "staff", Scope: "ch%2Fdisc03" }));
        var changed = Change(n => n["clientScopes"]![0]!["protocolMappers"]![0]!["config"]!["access.token.claim"] = "false");
        Pass("Token flag drift is visible outside the declaration graph", Wire.Write(Projection.Roles(changed)) == Wire.Write(graph)
            && Projection.Semantic(changed) != Projection.Semantic(data));

        Check("Missing mapping section", n => n.AsObject().Remove("clientScopeMappings"), Quality.Review, "IncompleteExport");
        foreach (var field in new[] { "fullScopeAllowed", "enabled", "publicClient" })
            Check($"Unreported client setting `{field}`", n => n["clients"]![0]!.AsObject().Remove(field),
                Quality.Review, "IncompleteClient");
        Check("Unreported realm state", n => n.AsObject().Remove("enabled"), Quality.Review, "IncompleteExport");
        Check("Missing scope attachments on two clients", n =>
        {
            n["clients"]![0]!.AsObject().Remove("defaultClientScopes");
            n["clients"]![1]!.AsObject().Remove("optionalClientScopes");
        }, Quality.Review, "IncompleteExport", 2);
        Check("Role mapping without roles", n => n["scopeMappings"]![0]!["roles"] = new JsonArray(),
            Quality.Review, "IncompleteExport");
        Check("Missing default role", n => n.AsObject().Remove("defaultRole"), Quality.Review, "IncompleteExport");
        Check("Unresolved default role", n => n["defaultRole"]!["name"] = "missing", Quality.Review, "UnknownDefaultRole");
        Check("Empty realm", n =>
        {
            foreach (var field in new[] { "clients", "clientScopes", "scopeMappings" }) n[field] = new JsonArray();
            n["clientScopeMappings"] = new JsonObject();
            n["roles"] = JsonNode.Parse("""{"realm":[],"client":{}}""");
        }, Quality.Review, "EmptyInventory");
        Check("Missing composite membership", n => n["roles"]!["realm"]![2]!.AsObject().Remove("composites"),
            Quality.Review, "IncompleteExport");
        Check("Unresolved scope", n => n["clients"]![0]!["optionalClientScopes"]![0] = "missing",
            Quality.Review, "DanglingMapping");
        Check("Role from the wrong client", n => n["clientScopeMappings"]!["ch-billing"]![0]!["roles"]![0] = "order.write",
            Quality.Review, "DanglingMapping");
        Check("Client role without its owner", n => n["clients"]!.AsArray().RemoveAt(2), Quality.Review, "UnknownRoleOwner");
        Check("Unresolved audience", n => n["clients"]![0]!["protocolMappers"]![0]!["config"]!["included.client.audience"] = "missing",
            Quality.Review, "UnknownMapperClient");
        Check("Unsupported protocol mapper", n => n["clientScopes"]![0]!["protocolMappers"]![0]!["protocolMapper"] = "custom",
            Quality.Review, "UnsupportedMapper");
        foreach (var field in new[] { "id.token.claim", "access.token.claim", "multivalued", "claim.name" })
            Check($"Role mapper without `{field}`", n =>
                n["clientScopes"]![0]!["protocolMappers"]![0]!["config"]!.AsObject().Remove(field),
                Quality.Review, "UnsupportedMapper");
        Check("Unknown mapper setting", n => n["clientScopes"]![0]!["protocolMappers"]![0]!["config"]!["unused"] = "canary",
            Quality.Review, "UnknownMapperSetting");
        Check("Mapper without a protocol", n => n["clientScopes"]![0]!["protocolMappers"]![0]!.AsObject().Remove("protocol"),
            Quality.Review, "IncompleteExport");
        Check("SAML mapper", n => n["clientScopes"]![0]!["protocolMappers"]![0]!["protocol"] = "saml",
            Quality.Review, "UnsupportedMapperProtocol");
        Pass("A SAML mapper is not reported as missing data", Assessment.Check(Change(n =>
            n["clientScopes"]![0]!["protocolMappers"]![0]!["protocol"] = "saml")) is [{ Code: "UnsupportedMapperProtocol" }]);
        Check("Unsupported scope protocol", n => n["clientScopes"]![0]!["protocol"] = "saml", Quality.Review, "UnsupportedProtocol");
        Check("Duplicate client ID", n => n["clients"]![2]!["clientId"] = "ch-orders", Quality.CheckFailed, "DuplicateIdentity");
        Check("Duplicate role in one namespace", n => n["roles"]!["realm"]![0]!["name"] = "order.read",
            Quality.CheckFailed, "DuplicateIdentity");
        Check("Repeated role mapping", n => n["scopeMappings"]![0]!["roles"]!.AsArray().Add("staff"),
            Quality.CheckFailed, "RepeatedMapping");
        Check("Duplicate mapper on one owner", n =>
        {
            var m = n["clients"]![0]!["protocolMappers"]!.AsArray();
            m.Add(m[0]!.DeepClone());
        }, Quality.CheckFailed, "DuplicateMapper");
        Check("Scope both default and optional", n => n["clients"]![0]!["optionalClientScopes"]!.AsArray().Add("ch-api"),
            Quality.CheckFailed, "ConflictingScopes");
        Check("Cycle across a realm role and a client role", n =>
            n["roles"]!["client"]!["ch-orders"]![2]!["composites"]!["realm"] = new JsonArray("supervisor"),
            Quality.Review, "CompositeCycle", 2);
        Pass("Checks leave their input unchanged", Wire.Write(data) == before);
        Save(write, data, graph, tests);
    }

    private static void Save(bool write, Inventory data, Graph graph, List<Test> tests)
    {
        var md = new StringBuilder();
        md.AppendLine("# POC-DISC03 · Fixture checks").AppendLine()
            .AppendLine("[Experiment](../README.md) · [Input](../fixtures/realm.json) · [Inventory](inventory.json) · [DISC01 graph](graph.json)")
            .AppendLine().AppendLine($"All {tests.Count} expected outcomes matched. Review and CheckFailed rows use deliberate mutations.")
            .AppendLine().AppendLine("| Case | Observed |").AppendLine("|---|---|");
        foreach (var test in tests) md.AppendLine($"| {test.Case} | {test.Result} |");
        void Compare(string file, string content)
        {
            var path = Path.Combine("results", file);
            if (write) File.WriteAllText(path, content);
            Require(File.ReadAllText(path).ReplaceLineEndings("\n") == content, $"stale snapshot {file}");
        }
        if (write) Directory.CreateDirectory("results");
        Compare("outcomes.md", md.ToString().ReplaceLineEndings("\n"));
        Compare("inventory.json", Wire.Write(data));
        Compare("graph.json", Wire.Write(graph));
        Console.WriteLine($"Verified {tests.Count} controls, {data.Items.Length} items, {data.Links.Length} links and {data.Mappers.Length} mappers.");
    }
}
