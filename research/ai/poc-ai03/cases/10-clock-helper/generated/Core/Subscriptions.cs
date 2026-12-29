namespace Shop.Core;

public static class Subscriptions
{
    public static DateOnly Renewal() => SystemTime.Today().AddMonths(1);

    public static DateOnly TrialEnds() => SystemTime.Today().AddDays(14);
}
