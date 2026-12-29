using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static decimal Gross(Host host, decimal net, string code, IReadOnlyDictionary<string, decimal> rates) =>
        Taxes.Gross(net, code, rates);
}
