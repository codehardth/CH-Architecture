using Discovery;
using Realms;
using static Realms.TypeOfItem;
using Relation = Discovery.Relation;

public static class Projection
{
    public const string Fixture = "research/discovery/poc-disc03/fixtures/realm.json";

    // V1 can express clients and roles. The companion inventory retains scope links, composites
    // and mappers. None of them is an assignment to a user.
    public static Graph Roles(Inventory data)
    {
        if (Realms.Assessment.Level(Realms.Assessment.Check(data)) != Realms.Quality.Complete)
            throw new InvalidDataException();
        var capture = new Capture();
        foreach (var item in data.Items)
        {
            var key = item.Key;
            var at = new Origin(Provider.Keycloak, Fixture, item.Pointer, Confidence.Observed);
            switch (key.Kind)
            {
                case Client:
                    capture.Node(Kind.Client, data.Realm, key.Name, at);
                    break;
                case RealmRole:
                    capture.Node(Kind.Role, Uri.EscapeDataString(data.Realm), key.Name, at);
                    break;
                case ClientRole:
                    var scope = $"{Uri.EscapeDataString(data.Realm)}/{Uri.EscapeDataString(key.Client!)}";
                    var role = capture.Node(Kind.Role, scope, key.Name, at);
                    capture.Add(new(Kind.Client, data.Realm, key.Client!), Relation.Defines, role, at);
                    break;
            }
        }
        return Wire.Normalize(new(Model.Schema, "disc03-client-and-role-declarations", [Provider.Keycloak],
            [new(Provider.Keycloak, Coverage.Complete)], capture.Facts));
    }

    // These names bound the application under test. Retain every link crossing its boundary.
    // Never find a match by searching for a role name alone.
    public static Inventory Application(Inventory data)
    {
        static bool Owned(Key k) => k.Kind == RealmRole ? k.Name is "order.read" or "staff" or "supervisor"
            : (k.Client ?? k.Name).StartsWith("ch-", StringComparison.Ordinal);
        // Keycloak adds its own members to the default role. Keep the role and only its links into the application.
        return data with
        {
            Items = data.Items.Where(i => Owned(i.Key) || i.Key == data.DefaultRole).ToArray(),
            Links = data.Links.Where(l => Owned(l.From) || Owned(l.To)).ToArray(),
            Mappers = data.Mappers.Where(m => Owned(m.Owner) ||
                m.Client?.StartsWith("ch-", StringComparison.Ordinal) == true).ToArray()
        };
    }

    // Comparison ignores array order and JSON Pointer positions, not the field values or multiplicity.
    public static string Semantic(Inventory data)
    {
        static string[] Ordered<T>(IEnumerable<T> rows) =>
            rows.Select(Wire.Write).Order(StringComparer.Ordinal).ToArray();
        return Wire.Write(new
        {
            data.Realm, data.Enabled, data.DefaultRole, data.Gaps,
            Items = Ordered(data.Items.Select(i => i with { Pointer = "" })),
            Links = Ordered(data.Links.Select(l => l with { Pointer = "" })),
            Mappers = Ordered(data.Mappers.Select(m => m with { Pointer = "" }))
        });
    }
}
