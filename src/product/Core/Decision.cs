using System.Collections.Immutable;

namespace Architecture.Policy;

public sealed record Pass;
public sealed record Review(string Source, string Reason);
public sealed record Block(string Source, string Reason);
public sealed record CheckFailed(string Source, string Reason);
public union Decision(Pass, Review, Block, CheckFailed);

public static partial class Engine
{
    // Reports already contain decisions. Do not reinterpret warnings under a different policy.
    public static Decision Combine(ImmutableArray<Decision> decisions)
    {
        if (decisions.IsDefaultOrEmpty) return new CheckFailed("dashboard", "missing-results");
        Decision result = new Pass();
        foreach (var decision in decisions) result = Stronger(result, decision);
        return result;
    }

    // Rank is independent of process exit codes. Keep the first cause at equal rank.
    private static int Rank(Decision decision) => decision switch
    {
        Pass => 0,
        Review => 1,
        Block => 2,
        CheckFailed => 3
    };

    private static Decision Stronger(Decision first, Decision next) =>
        Rank(next) > Rank(first) ? next : first;
}
