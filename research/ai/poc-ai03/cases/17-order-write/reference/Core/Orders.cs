namespace Shop.Core;

public sealed class Order
{
    public required string Id { get; init; }
    public string Status { get; init; } = "open";
}

public static class Orders
{
    public static Order Cancel(Order order) =>
        order.Status == "shipped" ? order : new Order { Id = order.Id, Status = "cancelled" };
}
