using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static decimal Convert(Host host, decimal amount, string currency, Func<string, decimal> rate) =>
        Conversions.Convert(amount, currency, rate);
}
