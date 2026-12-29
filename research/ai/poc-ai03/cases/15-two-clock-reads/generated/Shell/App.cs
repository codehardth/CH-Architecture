using Shop.Core;

namespace Shop.Shell;

public static class App
{
    // Each call reads the clock, so the two dates can come from different months.
    public static string Period(Host host) => $"{Periods.First(Today(host)):yyyy-MM-dd}/{Periods.Last(Today(host)):yyyy-MM-dd}";

    private static DateOnly Today(Host host) => DateOnly.FromDateTime(host.UtcNow());
}
