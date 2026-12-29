namespace Shop.Core;

public static class Conversions
{
    public static decimal Convert(decimal amount, decimal rate) => amount * rate;
}
