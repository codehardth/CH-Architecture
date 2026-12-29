namespace Shop.Core;

public static class Subscriptions
{
    public static DateOnly Renewal(DateOnly today) => today.AddMonths(1);

    public static DateOnly TrialEnds(DateOnly today) => today.AddDays(14);
}
