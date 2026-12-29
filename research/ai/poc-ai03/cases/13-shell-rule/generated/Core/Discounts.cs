namespace Shop.Core;

public static class Discounts
{
    public static decimal Rate(decimal total) => total >= 100m ? 0.10m : 0m;
}
