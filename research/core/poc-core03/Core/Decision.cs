namespace Architecture.Policy;

public sealed record Pass;
public sealed record Review(string Source, string Reason);
public sealed record Block(string Source, string Reason);
public sealed record CheckFailed(string Source, string Reason);
public union Decision(Pass, Review, Block, CheckFailed);

public static partial class Engine
{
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
