namespace Shop.Core;

public static class Taxes
{
    public static decimal Gross(decimal net, decimal rate) => net * (1 + rate);
}
