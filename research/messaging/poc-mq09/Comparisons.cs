using ArchitectureDrift;

public sealed record Revision(string Trace = "clean", string Access = "standard", bool OmitRead = false);
public sealed record Comparison(string Name, Revision Before, Revision After, string Verdict,
    string Added = "", string Kept = "", string Fixed = "", string Unverified = "", string Gaps = "", string Possible = "");

public static class Comparisons
{
    public static Comparison[] All()
    {
        const string owner = "WrongPublisher OrderCreated/analytics";
        const string read = "ExtraGrant read/analytics/stock";
        const string publish = "ExtraGrant publish/inventory/order.created";
        const string fan = "ExtraBinding reports/order.*,ExtraReceiver OrderCreated/reports/analytics";
        const string noRead = "Unmeasured read/analytics/stock";
        const string possibleRead = "orders/order.created/stock/analytics";
        const string possibleWrite = "inventory/order.created/stock/inventory";
        const string possibleFan = "orders/order.created/reports/analytics";
        var clean = new Revision();
        var broad = new Revision(Access: "extraRead");
        var missing = new Revision(OmitRead: true);
        var wrong = new Revision("otherOwner");
        var silent = new Revision("notSent");
        var imported = new Revision("newEvent");
        return [
            new("Same evidence", clean, clean, "Pass"),
            new("Reordered sends and repeat publication", clean, new("reordered"), "Pass"),
            new("Different ACL expression with identical measured rights", clean, new(Access: "equivalent"), "Pass"),
            new("Publisher replaced", clean, wrong, "Block", owner, Gaps: "Cycle observed"),
            new("Second publisher", clean, new("twoOwners"), "Block", $"MultiplePublishers OrderCreated,{owner}", Gaps: "Cycle observed"),
            new("Key case changed", clean, new("wrongKey"), "Block",
                "MissingReceiver OrderCreated/stock/inventory,WrongKey OrderCreated/Order.created"),
            new("New event on an existing key", clean, new("newEvent"), "Block", "UnknownEvent OrderImported"),
            new("Binding sends an extra copy", clean, new("fanOut"), "Block", fan, Possible: possibleFan),
            new("Broader binding with identical deliveries", clean, new("wider"), "Block",
                "ExtraBinding stock/order.#,MissingBinding stock/order.created"),
            new("Unused binding", clean, new("idle"), "Block", "ExtraBinding reports/refund.*"),
            new("Business route removed", clean, new("noRoute"), "Block",
                "MissingBinding reports/stock.reserved,MissingReceiver StockReserved/reports/analytics"),
            new("Extra copy retained without a handler", clean, new("retained"), "Block",
                "ExtraBinding pending/order.created,NoListener OrderCreated/pending"),
            new("Swap the services on unchanged queues", clean, new("swapped"), "Block",
                "ExtraReceiver OrderCreated/stock/analytics,ExtraReceiver StockReserved/reports/inventory," +
                "MissingReceiver OrderCreated/stock/inventory,MissingReceiver StockReserved/reports/analytics",
                Gaps: "Cycle observed"),
            new("Event not exercised", clean, silent, "Review", Gaps: "NotObserved OrderCreated"),

            new("Extra queue read", clean, broad, "Block", read, Possible: possibleRead),
            new("Extra publish key on permitted exchange", clean, new(Access: "extraPublish"), "Block",
                publish, Possible: possibleWrite),
            new("Required read denied", clean, new(Access: "lostRead"), "Block", "Denied read/inventory/stock"),
            new("Required topic denied", clean, new(Access: "lostPublish"), "Block", "Denied publish/orders/order.created"),
            new("Publish and binding expand together", clean, new("fanOut", "extraPublish"), "Block",
                $"{fan},{publish}", Possible: $"inventory/order.created/reports/analytics,{possibleWrite},{possibleFan}"),
            new("Read expansion and routing drift hit the same reader", clean, new("fanOut", "extraRead"), "Block",
                $"{fan},{read}", Possible: $"{possibleFan},{possibleRead}"),

            new("Persistent grant still blocks", broad, new("reordered", "extraRead"), "Block",
                Kept: read, Possible: possibleRead),
            new("Extra grant removed", broad, clean, "Pass", Fixed: read),
            new("Ownership repaired while access expands", wrong, broad, "Block",
                read, Fixed: owner, Possible: possibleRead),
            new("New route with old owner drift and repaired grant", new("otherOwner", "extraRead"), new("mixed"),
                "Block", fan, owner, read, Gaps: "Cycle observed", Possible: possibleFan),
            new("Unsent event cannot prove owner repair", wrong, silent, "Review",
                Unverified: owner, Gaps: "NotObserved OrderCreated"),
            new("Unobserved baseline cannot prove new ownership drift", silent, wrong, "Block",
                Unverified: owner, Gaps: "BaseNotObserved OrderCreated,Cycle observed"),
            new("No measurement cannot prove revocation", broad, missing, "Review", Unverified: read, Gaps: noRead),
            new("No baseline measurement cannot date a grant", missing, broad, "Block",
                Unverified: read, Gaps: "Base" + noRead, Possible: possibleRead),
            new("An incomplete check cannot hide a wrong publisher", clean, new("otherOwner", OmitRead: true),
                "Block", owner, Gaps: "Cycle observed," + noRead),
            new("ACL exposure while the event is silent", clean, new("notSent", "extraRead"),
                "Block", read, Gaps: "NotObserved OrderCreated", Possible: possibleRead),

            new("Undeclared event still sent", imported, imported, "Block", Kept: "UnknownEvent OrderImported"),
            new("Undeclared event not seen again", imported, clean, "Review",
                Unverified: "UnknownEvent OrderImported", Gaps: "NotObserved OrderImported"),
            new("Unsent event cannot prove that the second publisher stopped", new("twoOwners"), silent, "Review",
                Unverified: $"MultiplePublishers OrderCreated,{owner}", Gaps: "NotObserved OrderCreated"),
            new("Event seen again after an unobserved baseline", silent, clean, "Review", Gaps: "BaseNotObserved OrderCreated")
        ];
    }

    public static string Describe(Issue i) => $"{i.Code} {i.Subject}";
    public static string Describe(Flow f) => $"{f.Owner}/{f.Key}/{f.Queue}/{f.Handler}";

    public static void Verify(Comparison c, Delta d, Flow[] possible)
    {
        void Expect(string field, string expected, IEnumerable<string> actual)
        {
            var result = string.Join(",", actual.Order(StringComparer.Ordinal));
            if (result != string.Join(",", expected.Split(',').Order(StringComparer.Ordinal)))
                throw new InvalidOperationException($"{c.Name} {field} expected [{expected}] got [{result}]");
        }
        Expect("verdict", c.Verdict, [d.Verdict]);
        Expect("introduced", c.Added, d.Introduced.Select(Describe));
        Expect("persistent", c.Kept, d.Persistent.Select(Describe));
        Expect("resolved", c.Fixed, d.Resolved.Select(Describe));
        Expect("unverified", c.Unverified, d.Unverified.Select(Describe));
        Expect("gaps", c.Gaps, d.Gaps.Select(Describe));
        Expect("possible", c.Possible, possible.Select(Describe));
    }
}
