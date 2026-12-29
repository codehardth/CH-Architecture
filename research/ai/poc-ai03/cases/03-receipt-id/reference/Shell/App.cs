using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static Receipt Issue(Host host, decimal total) => Receipts.Create(host.NewId(), total);
}
