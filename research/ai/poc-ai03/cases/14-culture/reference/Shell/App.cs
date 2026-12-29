using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string Label(Host host, decimal amount) => Labels.For(amount);
}
