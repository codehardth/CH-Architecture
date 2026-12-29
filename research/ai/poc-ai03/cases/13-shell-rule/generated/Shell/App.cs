using Shop.Core;

namespace Shop.Shell;

public static class App
{
    // The rule is repeated here, so the boundary already differs from Discounts.Rate.
    public static decimal Quote(Host host, decimal total) => total > 100m ? total * 0.90m : total;
}
