namespace Shop;

public static class Pricing
{
    private static int updates;
    public static DateTime Read() => DateTime.UtcNow;
#if NET10_0_OR_GREATER
    public static int Double(int n) => n * 2;
#else
#error Expected SDK-generated framework symbols
#endif
    public static int Save() => ++updates;
    public static Guid Decide(Func<Guid> provide) => provide();
    public static Guid Forward(Func<Guid> next) => Decide(next);
}
