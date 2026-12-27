using Shop.Pricing;
using Shop.Vendor;

namespace Shop.Core;

public interface IQuote { int Read(); }
public abstract class Strategy { public abstract int Eval(); }

public static class Orders
{
    public static int Local(int value) => Twice(value);
    static int Twice(int value) => 2 * value;
    public static int Clock() => DateTime.UtcNow.Minute;
    public static int Nested() => First();
    static int First() => Last();
    static int Last() => DateTime.Now.Year;
    public static int Fixed(int amount) => Price.Fixed(amount);
    public static int Floating(int amount) => Price.Floating(amount);
    public static int Edit(int[] input) => Price.Adjust(input);
    public static int Property() => Price.Rate;
    public static int Extension(int amount) => amount.WithFee();
    public static int ReadFile() => Price.ReadFee();
    public static int Generic(int amount) => Price.Through(amount);
    public static int PureOverload() => Price.Select(7);
    public static int ImpureOverload() => Price.Select("q");
    public static int Initializer() => new Snapshot().Value;
    public static Manual Constructor() => new Manual();
    public static int ConvertUnit(Unit u) => u;
    public static Unit Add(Unit a, Unit b) => a + b;
    public static int Auto(Customer customer) => customer.Score;
    public static int Contract(IQuote source) => source.Read();
    public static int Polymorphic(Strategy strategy) => strategy.Eval();
    public static int Callback(Func<int> read) => read();
    public static int Late(dynamic input) => input.Price();
    public static int VendorQuote() => Provider.Quote(2);
    public static int VendorClock() => Provider.Refresh();
    public static int Deferred(IEnumerable<int> input)
    {
        int result = 0;
        foreach (var n in input) result += n;
        return result;
    }
    public static int Array(int[] input)
    {
        int result = 0;
        foreach (var n in input) result += n;
        return result;
    }
    public static int PureRecursive(int n) => n <= 0 ? 0 : PureRecursive(n - 1);
    public static int Cycle(int n) => Back(n);
    static int Back(int n) => n <= 0 ? Last() : Cycle(n - 1);
    public static int Diamond(bool takeLong) => takeLong ? First() : Last();
    public static int Mixed(Func<int> f) => f() + First();
    public static int LocalFunction()
    {
        static int Get() => Last();
        return Get();
    }
    public static int Independent() => 7;
    public static int StaticInit() => Cached.Get();
    public static int UnusedLocal() { static int Unused() => Last(); return nameof(Unused).Length; }
    static int Unreachable() => Environment.TickCount;
}
