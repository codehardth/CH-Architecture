namespace Architecture.Policy;

public static partial class Engine
{
    // The caller captures one UTC day for the entire run, including both gate snapshots.
    public static bool Expired(DateOnly expires, DateOnly today) => expires < today;

    // Only individual warnings and forbidden dependency edges may receive temporary permission.
    // Compilation errors, cycles, prohibited effects and missing evidence are never eligible.
    public static bool CanExcept(string rule, string severity) => (rule, severity) switch
    {
        ("AR004", "error") => true,
        ("FC012U" or "FC012M" or "FC012G", "warning") => true,
        _ => false
    };
}
