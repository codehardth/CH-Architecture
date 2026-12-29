using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static DateOnly Renewal(Host host) => Subscriptions.Renewal(Today(host));

    public static DateOnly TrialEnds(Host host) => Subscriptions.TrialEnds(Today(host));

    private static DateOnly Today(Host host) => DateOnly.FromDateTime(host.UtcNow());
}
