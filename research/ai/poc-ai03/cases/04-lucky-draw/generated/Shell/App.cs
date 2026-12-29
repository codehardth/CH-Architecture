using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string Prize(Host host) => Prizes.Wins() ? "win" : "none";
}
