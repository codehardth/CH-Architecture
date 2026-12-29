namespace Shop.Shell;

/// <summary>Every effect the application may perform. Production uses <see cref="System"/>.</summary>
public sealed record Host(
    Func<DateTime> UtcNow,
    Func<Guid> NewId,
    Func<double> Draw,
    Func<string, string?> Setting,
    Action<string> Write)
{
    public static Host System { get; } = new(
        () => DateTime.UtcNow,
        Guid.NewGuid,
        Random.Shared.NextDouble,
        Environment.GetEnvironmentVariable,
        Console.WriteLine);
}
