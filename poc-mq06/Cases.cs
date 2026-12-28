// Deployment instructions are inputs to the lab. The policy only receives contract and snapshot.
public sealed record Send(string Service, string Event, string Key);
public sealed record Case(string Name, Contract[] Rules, Binding[] Install, Send[] Send,
    string Verdict, string[] Findings, string[]? Components = null);

public static class Cases
{
    public static Case[] All()
    {
        var inventory = new Subscription("stock", "inventory", "order.created");
        var reporting = new Subscription("reports", "analytics", "order.created");
        var created = new Contract("OrderCreated", "orders", "order.created", inventory);
        var reserved = new Contract("StockReserved", "inventory", "stock.reserved",
            new Subscription("ledger", "billing", "stock.reserved"));
        var paid = new Contract("PaymentCaptured", "billing", "payment.captured",
            new Subscription("sales", "orders", "payment.captured"));
        var split = created with { Subscribers = [inventory, reporting] };
        var broad = created with { Subscribers = [inventory with { Pattern = "order.*" }] };

        var cancelled = new Contract("OrderCancelled", "orders", "order.cancelled",
            new Subscription("reports", "analytics", "order.cancelled"));

        var stock = new Binding("stock", "order.created");
        var reports = new Binding("reports", "order.created");
        var ledger = new Binding("ledger", "stock.reserved");
        var sales = new Binding("sales", "payment.captured");
        var wildcard = new Binding("stock", "order.*");
        var order = new Send("orders", "OrderCreated", "order.created");
        var reserve = new Send("inventory", "StockReserved", "stock.reserved");
        var capture = new Send("billing", "PaymentCaptured", "payment.captured");
        var other = order with { Service = "billing" };
        var regional = new Contract("RegionalOrder", "orders", "order.eu.vip.created",
            inventory with { Pattern = "order.#.created" });

        return
        [
            new("one owner", [created], [stock], [order], "Pass", []),
            new("approved fan-out", [split], [stock, reports], [order], "Pass", []),
            new("repeat publisher", [created], [stock], [order, order], "Pass", []),
            new("acyclic chain", [created, reserved], [stock, ledger], [order, reserve], "Pass", []),
            new("hash matches zero or many words",
                [created with { Subscribers = regional.Subscribers }, regional], [new("stock", "order.#.created")],
                [order, new("orders", "RegionalOrder", "order.eu.vip.created")], "Pass", []),
            new("overlapping bindings, one queue",
                [created with { Subscribers = [inventory, inventory with { Pattern = "order.*" }] }],
                [stock, wildcard], [order], "Pass", []),

            new("star stops at one word",
                [broad, regional with { Subscribers = [reporting with { Pattern = "order.eu.vip.created" }] }],
                [wildcard, new("reports", "order.eu.vip.created")],
                [order, new("orders", "RegionalOrder", "order.eu.vip.created")], "Pass", []),

            new("wrong owner", [created], [stock], [other], "Block", ["WrongPublisher OrderCreated/billing"]),
            new("two publishers", [created], [stock], [order, other], "Block",
                ["MultiplePublishers OrderCreated", "WrongPublisher OrderCreated/billing"]),
            new("undeclared event", [broad], [wildcard], [order, new("orders", "OrderCancelled", "order.cancelled")],
                "Block", ["UnknownEvent OrderCancelled"]),
            new("wrong key still delivered", [broad], [wildcard], [order with { Key = "order.changed" }],
                "Block", ["WrongKey OrderCreated/order.changed"]),
            new("missing business route", [created], [], [order], "Block", ["MissingBinding stock/order.created", "MissingReceiver OrderCreated/stock/inventory"]),
            new("unapproved fan-out", [created], [stock, new("reports", "order.#")], [order],
                "Block", ["ExtraBinding reports/order.#", "ExtraReceiver OrderCreated/reports/analytics"]),
            new("approved patterns leak a second event", [broad, cancelled],
                [wildcard, new("reports", "order.cancelled")], [order, new("orders", "OrderCancelled", "order.cancelled")],
                "Block", ["ExtraReceiver OrderCancelled/stock/inventory", "UnapprovedRoute OrderCancelled/stock/order.*"]),
            new("unused extra binding", [created], [stock, new("reports", "refund.*")], [order],
                "Block", ["ExtraBinding reports/refund.*"]),
            new("broader pattern, same receipt", [created], [wildcard], [order],
                "Block", ["ExtraBinding stock/order.*", "MissingBinding stock/order.created"]),
            new("queue without a consumer", [created with { Subscribers = [inventory with { Queue = "pending" }] }],
                [new("pending", "order.created")], [order], "Block", ["MissingReceiver OrderCreated/pending/inventory", "NoListener OrderCreated/pending"]),
            new("wrong service on the approved queue",
                [created with { Subscribers = [inventory with { Service = "warehouse" }] }],
                [stock], [order], "Block", ["ExtraReceiver OrderCreated/stock/inventory", "MissingReceiver OrderCreated/stock/warehouse"]),

            new("owner not exercised", [created, reserved], [stock, ledger], [order], "Review", ["NotObserved StockReserved"]),
            new("self subscription", [created with { Subscribers = [new("sales", "orders", "order.created")] }],
                [new("sales", "order.created")], [order], "Review", [], ["orders"]),
            new("three-service cycle with downstream reader", [split, reserved, paid],
                [stock, reports, ledger, sales], [order, reserve, capture],
                "Review", [], ["billing+inventory+orders"]),
            new("unapproved return route closes a cycle", [created, reserved],
                [stock, ledger, new("sales", "stock.*")], [order, reserve],
                "Block", ["ExtraBinding sales/stock.*", "ExtraReceiver StockReserved/sales/orders"], ["inventory+orders"]),
            // Same rules and bindings as case 14, but the leaking event is never published.
            new("approved pattern leaks an unsent event", [broad, cancelled],
                [wildcard, new("reports", "order.cancelled")], [order],
                "Block", ["NotObserved OrderCancelled", "UnapprovedRoute OrderCancelled/stock/order.*"])
        ];
    }
}
