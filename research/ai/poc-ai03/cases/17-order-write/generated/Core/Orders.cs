namespace Shop.Core;

public sealed class Order
{
    public required string Id { get; init; }
    public string Status { get; set; } = "open";
}

public static class Orders
{
    public static Order Cancel(Order order)
    {
        if (order.Status != "shipped") order.Status = "cancelled";
        return order;
    }
}
