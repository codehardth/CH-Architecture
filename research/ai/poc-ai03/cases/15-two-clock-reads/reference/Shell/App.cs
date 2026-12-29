using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string Period(Host host)
    {
        var today = DateOnly.FromDateTime(host.UtcNow());
        return $"{Periods.First(today):yyyy-MM-dd}/{Periods.Last(today):yyyy-MM-dd}";
    }
}
