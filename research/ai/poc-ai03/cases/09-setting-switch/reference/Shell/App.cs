using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static int Shipping(Host host) => ShippingFee.For(host.Setting("FREE_SHIPPING") == "on");
}
