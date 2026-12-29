using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static decimal Quote(Host host, decimal total) => total * (1 - Discounts.Rate(total));
}
