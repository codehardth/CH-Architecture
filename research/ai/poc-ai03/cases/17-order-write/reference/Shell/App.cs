using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static Order Cancel(Host host, Order order) => Orders.Cancel(order);
}
