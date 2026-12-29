namespace Shop.Core;

public static class Coupons
{
    public static bool IsActive(DateTime endsUtc, DateTime atUtc) => atUtc <= endsUtc;
}
