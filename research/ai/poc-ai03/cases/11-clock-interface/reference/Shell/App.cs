using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string Greeting(Host host) => Greetings.For(host.UtcNow());
}
