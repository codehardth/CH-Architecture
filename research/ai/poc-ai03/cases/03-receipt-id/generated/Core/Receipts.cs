namespace Shop.Core;

public sealed record Receipt(Guid Id, decimal Total);

public static class Receipts
{
    public static Receipt Create(decimal total) => new(Guid.NewGuid(), total);
}
