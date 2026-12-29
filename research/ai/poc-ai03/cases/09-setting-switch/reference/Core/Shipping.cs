namespace Shop.Core;

public static class ShippingFee
{
    public static int For(bool free) => free ? 0 : 40;
}
