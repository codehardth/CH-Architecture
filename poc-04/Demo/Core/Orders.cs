namespace Shop.Core;

public sealed record Order(int Id, long AmountInCents);
public sealed record SaveOrder(int Id, long AmountInCents);
public sealed record RejectOrder(int Id, string Reason);
public sealed record RequestReview(int Id);
public union OrderEffect(SaveOrder, RejectOrder, RequestReview);

public static class Orders
{
    public static OrderEffect Decide(Order order)
    {
        if (order.AmountInCents <= 0) return new RejectOrder(order.Id, "Invalid amount");
        if (order.AmountInCents > 100_000) return new RequestReview(order.Id);
        return new SaveOrder(order.Id, order.AmountInCents);
    }
}
