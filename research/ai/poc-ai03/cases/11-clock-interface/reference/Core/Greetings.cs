namespace Shop.Core;

public static class Greetings
{
    public static string For(DateTime utcNow) => utcNow.Hour < 12 ? "good morning" : "hello";
}
