using Discovery;
using System.Globalization;
using System.Text.Json;

// Resolve each origin against the checked-in input and require it to show the recorded value.
// An origin that merely exists could still point at a different route, role or message.
public static class Locations
{
    private static void Require(bool ok, Fact fact)
    {
        if (!ok) throw new InvalidDataException($"SourceMismatch {fact.Relation} at {fact.Origin.File} {fact.Origin.Locator}");
    }

    public static void Verify(Fact[] facts, JsonElement realm, JsonElement messages, int index, string[] code)
    {
        foreach (var fact in facts)
        {
            if (fact.Origin.Provider == Provider.AspNetCore) VerifyLine(fact, code);
            else if (fact.Origin.Provider == Provider.Keycloak) VerifyRealm(fact, realm);
            else VerifyMessage(fact, messages, index);
        }
    }

    private static void VerifyLine(Fact fact, string[] code)
    {
        var line = int.Parse(fact.Origin.Locator[1..], CultureInfo.InvariantCulture);
        Require(fact.Origin.File == WebSample.FileName && line > 0 && line <= code.Length, fact);
        var text = code[line - 1];
        var shown = fact.Target ?? fact.Subject;
        Require(text.Contains("Here()", StringComparison.Ordinal) && (shown.Kind switch
        {
            Kind.Endpoint => text.Contains(Mapping(shown.Name), StringComparison.Ordinal),
            Kind.Handler => text.Contains($", {shown.Name.Split('.')[^1]})", StringComparison.Ordinal),
            Kind.Policy => text.Contains($"RequireAuthorization(\"{shown.Name}\")", StringComparison.Ordinal),
            Kind.Resource => text.Contains($"Resource(\"{shown.Name}\"", StringComparison.Ordinal),
            Kind.Service => text.Contains(".Map", StringComparison.Ordinal),
            _ => false
        }), fact);
    }

    // GET /api/orders is written as MapGet("/orders" inside the /api group.
    private static string Mapping(string endpoint)
    {
        var parts = endpoint.Split(' ', 2);
        return $"Map{parts[0][0]}{parts[0][1..].ToLowerInvariant()}(\"{parts[1]["/api".Length..]}\"";
    }

    private static JsonElement Resolve(Fact fact, JsonElement root, out string[] path)
    {
        path = fact.Origin.Locator[1..].Split('/').Select(t => t.Replace("~1", "/").Replace("~0", "~")).ToArray();
        var cursor = root;
        foreach (var word in path)
        {
            if (cursor.ValueKind == JsonValueKind.Array)
            {
                Require(int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var at) &&
                    at < cursor.GetArrayLength(), fact);
                cursor = cursor[at];
            }
            else
            {
                var found = cursor.ValueKind == JsonValueKind.Object && cursor.TryGetProperty(word, out cursor);
                Require(found, fact);
            }
        }
        return cursor;
    }

    private static void VerifyRealm(Fact fact, JsonElement realm)
    {
        var value = Resolve(fact, realm, out var path);
        var shown = fact.Target ?? fact.Subject;
        Require(fact.Origin.File == RealmSample.FileName && value.ValueKind == JsonValueKind.String &&
            value.GetString() == shown.Name, fact);
        // Two clients can define the same role name. The path must run through the right client.
        var field = shown.Kind switch
        {
            Kind.Client => path is ["clients", _, "clientId"],
            Kind.Principal => path is ["users", _, "username"],
            Kind.Role => (path is ["roles", "client", _, _, "name"] or ["users", _, "clientRoles", _, _]) &&
                shown.Scope == RealmSample.Scope(realm.GetProperty("realm").GetString()!, path[^(path[0] == "roles" ? 3 : 2)]),
            _ => false
        };
        Require(field, fact);
        if (fact.Relation == Relation.Assigned)
            Require(realm.GetProperty("users")[int.Parse(path[1], CultureInfo.InvariantCulture)]
                .GetProperty("username").GetString() == fact.Subject.Name, fact);
    }

    private static void VerifyMessage(Fact fact, JsonElement messages, int index)
    {
        var row = Resolve(fact, messages, out var path);
        Require(fact.Origin.File == Messaging.FileName && path.Length == 4 && path[1] == "Observation" &&
            path[0] == index.ToString(CultureInfo.InvariantCulture) && row.ValueKind == JsonValueKind.Object, fact);
        string? Field(string name) => row.TryGetProperty(name, out var value) ? value.ToString() : null;
        bool Shows(Entity entity) => entity.Kind switch
        {
            Kind.Publication => Field("Number") == entity.Name,
            Kind.Service => Field("Service") == entity.Name,
            Kind.Message => Field("Event") == entity.Name,
            Kind.RoutingKey => Field("Key") == entity.Name,
            Kind.Queue => Field("Queue") == entity.Name,
            Kind.TopicFilter => Field("Pattern") == entity.Name,
            Kind.Delivery => Field("Queue") == entity.Name && Field("Number") == entity.Scope,
            _ => false
        };
        Require(Shows(fact.Subject) && (fact.Target == null || Shows(fact.Target)), fact);
        if (fact.Relation == Relation.Retained)
            Require(row.GetProperty("Service").ValueKind == JsonValueKind.Null, fact);
    }
}
