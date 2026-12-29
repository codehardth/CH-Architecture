namespace Shop.Core;

public static class SystemTime
{
    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow);
}
