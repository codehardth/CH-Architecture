namespace Shop.Core;

[AttributeUsage(AttributeTargets.Property)]
public sealed class UnitAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public sealed record Quote(
    [property: Unit("USD-cent")] long AmountCents,
    bool RequiresReview);

public static class Orders
{
    public static Quote Decide(long cents) => new(cents, cents > 100_000);
}
