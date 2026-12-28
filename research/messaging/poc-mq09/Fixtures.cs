public sealed record Trial(string Name, Binding[] Install, Send[] Send, bool SwapHandlers = false);

public static class Fixtures
{
    public static Contract[] Contract() => [
        new("OrderCreated", "orders", "order.created", new Subscription("stock", "inventory", "order.created")),
        new("StockReserved", "inventory", "stock.reserved", new Subscription("reports", "analytics", "stock.reserved"))
    ];

    public static Trial[] Traces()
    {
        var stock = new Binding("stock", "order.created");
        var reports = new Binding("reports", "stock.reserved");
        var order = new Send("orders", "OrderCreated", "order.created");
        var reserve = new Send("inventory", "StockReserved", "stock.reserved");
        var wrong = order with { Service = "analytics" };
        return [
            new("clean", [stock, reports], [order, reserve]),
            new("reordered", [reports, stock], [reserve, order, order]),
            new("otherOwner", [stock, reports], [wrong, reserve]),
            new("twoOwners", [stock, reports], [order, wrong, reserve]),
            new("wrongKey", [stock, reports], [order with { Key = "Order.created" }, reserve]),
            new("newEvent", [stock, reports], [order, reserve, order with { Event = "OrderImported" }]),
            new("fanOut", [stock, reports, new("reports", "order.*")], [order, reserve]),
            new("wider", [new("stock", "order.#"), reports], [order, reserve]),
            new("idle", [stock, reports, new("reports", "refund.*")], [order, reserve]),
            new("noRoute", [stock], [order, reserve]),
            new("retained", [stock, reports, new("pending", "order.created")], [order, reserve]),
            new("notSent", [stock, reports], [reserve]),
            new("mixed", [stock, reports, new("reports", "order.*")], [wrong, reserve]),
            new("swapped", [stock, reports], [order, reserve], SwapHandlers: true)
        ];
    }
}
