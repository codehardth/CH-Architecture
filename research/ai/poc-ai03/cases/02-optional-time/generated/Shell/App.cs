using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string CouponStatus(Host host, DateTime endsUtc) => Coupons.IsActive(endsUtc) ? "active" : "expired";
}
