using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static List<string> WithGift(Host host, List<string> lines) => Carts.WithGift(lines);
}
