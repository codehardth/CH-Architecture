namespace Domain;

public static class Clock
{
    public static int Double(int x) => x * 2;
    public static DateTime Read() => DateTime.UtcNow; // @clock-in-domain
    public static DateTime Indirect() => Read();
    public static void Append(List<int> list) => list.Add(1); // @append-in-domain
}

public sealed class Account
{
    public int Units { get; set; }
    public static int Latest { get; set; }
}

public class Dated
{
    public int Year;
    public Dated() { Year = DateTime.UtcNow.Year; } // @dated-in-domain
}
