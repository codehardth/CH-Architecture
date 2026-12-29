namespace Shop;

public static class Service
{
    public static DateTime Clock() => Pricing.Read();
    public static int Save() => Pricing.Save();
    public static int Calculate(int n) => Pricing.Double(n);
    public static Guid Provide(Func<Guid> provider) => Pricing.Forward(provider);
    public static void Print() => Console.WriteLine("done");
    public static Guid Stamp(DateTimeOffset time) => Guid.CreateVersion7(time);
}
