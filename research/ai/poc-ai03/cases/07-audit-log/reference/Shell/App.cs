using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static bool Approve(Host host, int amount)
    {
        var approved = Refunds.Approve(amount);
        if (!approved) host.Write($"refused {amount}");
        return approved;
    }
}
