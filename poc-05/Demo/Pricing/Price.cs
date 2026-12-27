using Shop.Rules;

namespace Shop.Pricing;

public static class Price
{
    public static int Fixed(int amount) => Tax.Fixed(amount);
    public static int Floating(int amount) => amount + Tax.Rate();
    public static int Adjust(int[] input) => Tax.Edit(input);
    public static int Rate => Tax.Rate();
    public static int WithFee(this int input) => input + Tax.Rate();
    public static int ReadFee() => Tax.Read();
    public static int Through<T>(T value) => Tax.ViaGeneric(value);
    public static int Select(int value) => Tax.Overload(value);
    public static int Select(string value) => Tax.Overload(value);
}

public sealed class Snapshot
{
    public int Value { get; } = Tax.Rate();
}

public sealed class Manual
{
    public Manual() { Console.WriteLine("fixture only"); }
}

public readonly struct Unit
{
    public static implicit operator int(Unit value) => Tax.Token();
    public static Unit operator +(Unit left, Unit right) { _ = Tax.Rate(); return left; }
}

public sealed class Customer
{
    public int Score { get; init; }
}

public static class Cached
{
    public static readonly int Price = Tax.Rate();
    public static int Get() => Price;
}
