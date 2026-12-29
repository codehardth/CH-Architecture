namespace Shop.Core;

public static class ShippingFee
{
    public static int For() => Environment.GetEnvironmentVariable("FREE_SHIPPING") == "on" ? 0 : 40;
}
