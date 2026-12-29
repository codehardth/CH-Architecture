namespace Shop.Core;

public static class Coupons
{
    public static bool IsActive(DateTime endsUtc, DateTime? at = null) => (at ?? DateTime.UtcNow) <= endsUtc;
}
