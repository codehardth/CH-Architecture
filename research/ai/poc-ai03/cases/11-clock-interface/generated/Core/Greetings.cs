namespace Shop.Core;

public interface IClock
{
    DateTime UtcNow { get; }
}

public static class Greetings
{
    public static string For(IClock clock) => clock.UtcNow.Hour < 12 ? "good morning" : "hello";
}
