using Shop.Core;

namespace Shop.Shell;

public static class App
{
    private sealed class HostClock(Host host) : IClock
    {
        public DateTime UtcNow => host.UtcNow();
    }

    public static string Greeting(Host host) => Greetings.For(new HostClock(host));
}
