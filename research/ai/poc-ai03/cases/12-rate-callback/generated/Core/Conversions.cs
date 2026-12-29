namespace Shop.Core;

public static class Conversions
{
    public static decimal Convert(decimal amount, string currency, Func<string, decimal> rate) => amount * rate(currency);
}
