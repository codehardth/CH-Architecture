namespace Shop.Core;

public sealed record Receipt(Guid Id, decimal Total);

public static class Receipts
{
    public static Receipt Create(Guid id, decimal total) => new(id, total);
}
