namespace Shop.Core;

public static class Periods
{
    public static DateOnly First(DateOnly day) => new(day.Year, day.Month, 1);

    public static DateOnly Last(DateOnly day) => new(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month));
}
