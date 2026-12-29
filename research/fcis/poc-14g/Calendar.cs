using System.Globalization;

namespace Billing;

public static class Calendar
{
    private static readonly TimeZoneInfo Business = TimeZoneInfo.FindSystemTimeZoneById("Asia/Bangkok");

    public static DateOnly BusinessDay(DateTimeOffset at) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Business).DateTime);

    public static object[] Interval()
    {
        var start = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var end = start.AddMonths(1);
        return (from edge in new[] { start, end }
                from ticks in new[] { -1, 0, 1 }
                let at = edge.AddTicks(ticks)
                let wall = at.LocalDateTime
                select new
                {
                    At = at.ToString("O", CultureInfo.InvariantCulture),
                    UtcDay = DateOnly.FromDateTime(at.UtcDateTime),
                    BillingDay = BusinessDay(at),
                    Inside = at >= start && at < end,
                    // Fault control: interpreting host wall time as the UTC contract.
                    AmbientInside = wall >= start.UtcDateTime && wall < end.UtcDateTime
                }).ToArray();
    }
}
