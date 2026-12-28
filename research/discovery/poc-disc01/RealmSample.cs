using Discovery;

// Deliberately small, synthetic projection. Reject raw exports and unexpected fields.
public static class RealmSample
{
    public const string FileName = "research/discovery/poc-disc01/fixtures/realm.json";
    private sealed record Client(string ClientId);
    private sealed record Role(string Name);
    private sealed record Roles(Dictionary<string, Role[]> Client);
    private sealed record Principal(string Username, Dictionary<string, string[]> ClientRoles);
    private sealed record Realm([property: System.Text.Json.Serialization.JsonPropertyName("realm")] string RealmName, Client[] Clients, Roles Roles, Principal[] Users);

    private static string Pointer(string value) => value.Replace("~", "~0").Replace("/", "~1");
    private static Origin At(string pointer) => new(Provider.Keycloak, FileName, pointer, Confidence.Observed);

    public static string Scope(string realm, string client) =>
        $"{Uri.EscapeDataString(realm)}/{Uri.EscapeDataString(client)}";

    public static Fact[] Read(string json)
    {
        var input = Wire.Read<Realm>(json);
        var graph = new Capture();
        var realm = input.RealmName;

        for (var i = 0; i < input.Clients.Length; i++)
            graph.Node(Kind.Client, realm, input.Clients[i].ClientId, At($"/clients/{i}/clientId"));

        foreach (var (client, roles) in input.Roles.Client)
        {
            for (var i = 0; i < roles.Length; i++)
            {
                var at = At($"/roles/client/{Pointer(client)}/{i}/name");
                var role = graph.Node(Kind.Role, Scope(realm, client), roles[i].Name, at);
                graph.Add(new(Kind.Client, realm, client), Relation.Defines, role, at);
            }
        }
        for (var i = 0; i < input.Users.Length; i++)
        {
            var user = input.Users[i];
            var principal = graph.Node(Kind.Principal, realm, user.Username, At($"/users/{i}/username"));
            foreach (var (client, roles) in user.ClientRoles)
                for (var j = 0; j < roles.Length; j++)
                    graph.Add(principal, Relation.Assigned, new(Kind.Role, Scope(realm, client), roles[j]),
                        At($"/users/{i}/clientRoles/{Pointer(client)}/{j}"));
        }
        return graph.Facts;
    }
}
