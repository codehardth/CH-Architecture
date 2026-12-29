using Matching;
using System.Text.Json.Nodes;
using Mq = Adapters;

// Single changes to the fixtures. These results are asserted here and stay out of the saved evidence.
public static class Controls
{
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidDataException("Unexpected control " + name);
    }

    private static JsonObject Mapper(string name, string type, params (string, string)[] settings)
    {
        var config = new JsonObject { ["access.token.claim"] = "true", ["id.token.claim"] = "false" };
        foreach (var (key, value) in settings) config[key] = value;
        return new() { ["name"] = name, ["protocol"] = "openid-connect", ["protocolMapper"] = type, ["config"] = config };
    }

    private static readonly (string, string)[] Flat =
        [("claim.name", "permission"), ("jsonType.label", "String"), ("multivalued", "true")];

    // The corrected realm links order.read. Each change must remove that link or keep it for the stated reason.
    public static int Roles(string corrected)
    {
        JsonObject Fixed(bool access) => Mapper("fixed", "oidc-hardcoded-claim-mapper", ("claim.name", "permission"),
            ("claim.value", "order.write"), ("access.token.claim", access ? "true" : "false"));
        (string Name, string Expected, Action<JsonNode, JsonNode, JsonNode> Edit)[] cases = [
            ("unchanged", "DirectPath", (_, _, _) => { }),
            ("disabled target", "InactiveClient", (r, _, _) => r["clients"]![1]!["enabled"] = false),
            ("unscoped role", "NotDirectlyScoped", (r, _, _) => r["clientScopeMappings"]!.AsObject().Remove("ch-orders")),
            ("full scope", "DirectPath", (r, web, _) =>
            {
                r["clientScopeMappings"]!.AsObject().Remove("ch-orders");
                web["fullScopeAllowed"] = true;
            }),
            ("other audience", "AudienceUnconfirmed", (_, web, _) =>
                web["protocolMappers"]![0]!["config"]!["included.client.audience"] = "ch-billing"),
            ("audience outside the access token", "AudienceUnconfirmed", (_, web, _) =>
                web["protocolMappers"]![0]!["config"]!["access.token.claim"] = "false"),
            ("roles outside the access token", "MapperUnresolved", (_, _, map) => map["access.token.claim"] = "false"),
            ("role prefix", "ClaimPathMismatch", (_, _, map) => map["usermodel.clientRoleMapping.rolePrefix"] = "orders:"),
            ("single value", "ClaimShapeUnknown", (_, _, map) => map["multivalued"] = "false"),
            ("other type", "ClaimShapeUnknown", (_, _, map) => map["jsonType.label"] = "JSON"),
            ("unknown setting", "ClaimShapeUnknown", (_, _, map) => map["future.setting"] = "true"),
            ("second source", "ClaimShapeUnknown", (_, web, _) => web["protocolMappers"]!.AsArray().Add(
                Mapper("billing", "oidc-usermodel-client-role-mapper",
                    [("usermodel.clientRoleMapping.clientId", "ch-billing"), .. Flat]))),
            ("hard-coded claim", "ClaimShapeUnknown", (_, web, _) => web["protocolMappers"]!.AsArray().Add(Fixed(true))),
            ("hard-coded claim in a scope", "ClaimShapeUnknown", (r, _, _) =>
                r["clientScopes"]![0]!["protocolMappers"]!.AsArray().Add(Fixed(true))),
            ("hard-coded claim outside the access token", "DirectPath", (_, web, _) =>
                web["protocolMappers"]!.AsArray().Add(Fixed(false)))
        ];
        foreach (var (name, expected, edit) in cases)
        {
            var root = JsonNode.Parse(corrected)!;
            edit(root, root["clients"]![0]!, root["clientScopes"]![0]!["protocolMappers"]![0]!["config"]!);
            var offer = Catalog.Roles(RealmReader.Read(root.ToJsonString()), "ch-web", "permission")
                .Single(o => o.Key is { Kind: Kind.ClientRole, Owner: "ch-orders", Name: "order.read" });
            Require(offer.Reason == expected && offer.Prior == (expected == "DirectPath" ? Level.Pass : Level.Review), name);
        }
        return cases.Length;
    }

    // A finding of the resolver or the realm reader must survive even when no route carries it.
    public static int Upstream(AuthorizationCoverage.Evidence[] routes, Resolution.Policy policy, string corrected)
    {
        Matching.Report Join(string[] gaps, DateOnly day, string realm) => Match.Join(Catalog.Api("control", Resolution.Resolver.Run(
            Study.Capture.Http("shop", new(routes, gaps)), policy, day), RealmReader.Read(realm), "ch-web", "ch-orders", "permission"));
        var last = new DateOnly(2027, 3, 31);
        Require(!Join([], last, corrected).Rows.Any(r => !r.At.StartsWith("/rows/", StringComparison.Ordinal)), "clean upstream");
        Require(Join(["Unread"], last, corrected).Rows.Any(r =>
            r is { At: "/issues/0", Level: Level.Review, Code: "SnapshotIssues" }), "snapshot issue");
        Require(Join([], last.AddDays(1), corrected).Rows.Any(r =>
            r is { At: "/exceptions/0", Level: Level.Block, Code: "Expired" }), "expired exception");
        var root = JsonNode.Parse(corrected)!;
        root.AsObject().Remove("defaultRole");
        Require(Join([], last, root.ToJsonString()).Issues.Any(x => x == "PartialCatalog"), "partial realm");
        return 4;
    }

    public static int Queues(Mq.Observation sample, string stock)
    {
        Matching.Report Join(Mq.Observation observed, Action<JsonNode> edit)
        {
            var root = JsonNode.Parse(stock)!;
            edit(root);
            return Match.Join(Catalog.Messaging("control", observed, DefinitionReader.Read(root.ToJsonString())));
        }
        Require(Join(sample, r => r["original_vhost_name"] = "other").Rows.Any(r => r.Code == "Missing"), "other vhost");
        Require(Join(sample, r => r["exchanges"]![0]!["type"] = "headers").Rows.Any(r => r.Code == "Incomplete"), "unread exchange");
        var idle = sample.Listeners[0] with { Queue = "idle", Contract = "Shop.OrderCancelled" };
        Require(Join(sample with { Listeners = [.. sample.Listeners, idle] }, _ => { }).Rows.Any(r =>
            r is { At: "/listeners/1", Level: Level.Review, Code: "Unexercised" }), "idle listener");
        return 3;
    }

    public static int Codes()
    {
        var key = new Key(Kind.Queue, "shop", "orders", "stock");
        var report = Match.Join(new("a", "a", true, [new("/need", key, Level.Pass, "Received")],
            [new("/one", key, Level.Pass, "Reachable"), new("/two", key, Level.CheckFailed, "Unreadable")]));
        Require(report.Rows is [{ Level: Level.CheckFailed, Code: "Unreadable" }], "failed candidate");
        return 1;
    }
}
