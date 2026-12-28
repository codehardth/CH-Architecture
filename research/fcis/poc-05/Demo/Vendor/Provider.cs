namespace Shop.Vendor;

// The scanner receives only a reference to this assembly in the default run.
public static class Provider
{
    public static int Quote(int quantity) => quantity * 2;
    public static int Refresh() => DateTime.UtcNow.Minute;
}
