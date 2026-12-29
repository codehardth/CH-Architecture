using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static bool Approve(Host host, int amount) => Refunds.Approve(amount);
}
