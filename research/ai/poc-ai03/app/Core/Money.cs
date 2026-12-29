namespace Shop.Core;

public readonly record struct Money(decimal Amount)
{
    public Money Plus(Money other) => new(Amount + other.Amount);
}
