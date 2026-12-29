using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string Reserve(Host host, string sku, int units) =>
        Reservations.CanReserve(sku, units) ? "reserved" : "short";
}
