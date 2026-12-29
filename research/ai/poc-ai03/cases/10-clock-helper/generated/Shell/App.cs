using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static DateOnly Renewal(Host host) => Subscriptions.Renewal();

    public static DateOnly TrialEnds(Host host) => Subscriptions.TrialEnds();
}
