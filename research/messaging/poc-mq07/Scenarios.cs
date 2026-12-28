public enum Schedule
{
    Serial, ParallelClean, Reversed, Parallel, Retry, DuplicateRace, OtherKey, Join, Gap, Conflict,
    CrashBefore, CrashStaged, CrashAfter, CrashDrain
}

public sealed record Scenario(string Name, Schedule Schedule, Strategy Strategy, string Expected, string Reason)
{
    public static readonly Scenario[] All =
    [
        new("serial-blind", Schedule.Serial, Strategy.Blind, "Review", "UnconditionalWrite"),
        new("serial-checked", Schedule.Serial, Strategy.ReadThenWrite, "Review", "NonAtomicCheck"),
        new("serial-cas", Schedule.Serial, Strategy.SkipGap, "Review", "NoGapRecovery"),
        new("serial-sequenced", Schedule.Serial, Strategy.Sequenced, "Pass", "Contiguous"),
        new("two-consumers-clean", Schedule.ParallelClean, Strategy.Blind, "Review", "ConcurrentUnconditionalWrite"),
        new("reversed-blind", Schedule.Reversed, Strategy.Blind, "Block", "OutOfOrder"),
        new("reversed-cas", Schedule.Reversed, Strategy.SkipGap, "Block", "MissingEffect"),
        new("reversed-sequenced", Schedule.Reversed, Strategy.Sequenced, "Pass", "Contiguous"),
        new("parallel-blind", Schedule.Parallel, Strategy.Blind, "Block", "OutOfOrder"),
        new("parallel-sequenced", Schedule.Parallel, Strategy.Sequenced, "Pass", "Contiguous"),
        new("retry-blind", Schedule.Retry, Strategy.Blind, "Block", "OutOfOrder"),
        new("retry-sequenced", Schedule.Retry, Strategy.Sequenced, "Pass", "Contiguous"),
        new("read-write-race", Schedule.DuplicateRace, Strategy.ReadThenWrite, "Block", "DuplicateEffect"),
        new("cas-race", Schedule.DuplicateRace, Strategy.Sequenced, "Pass", "Contiguous"),
        new("skip-gap-race", Schedule.DuplicateRace, Strategy.SkipGap, "Review", "NoGapRecovery"),
        new("independent-orders", Schedule.OtherKey, Strategy.Sequenced, "Pass", "Contiguous"),
        new("consumer-joins", Schedule.Join, Strategy.Sequenced, "Pass", "Contiguous"),
        new("missing-paid", Schedule.Gap, Strategy.Sequenced, "Review", "MissingPredecessor"),
        new("changed-payment", Schedule.Conflict, Strategy.Sequenced, "Block", "ConflictingPayload"),
        new("restart-before-write", Schedule.CrashBefore, Strategy.Sequenced, "Pass", "Contiguous"),
        new("restart-staged", Schedule.CrashStaged, Strategy.Sequenced, "Pass", "Contiguous"),
        new("restart-blind", Schedule.CrashAfter, Strategy.Blind, "Block", "DuplicateEffect"),
        new("restart-sequenced", Schedule.CrashAfter, Strategy.Sequenced, "Pass", "Contiguous"),
        new("restart-mid-drain", Schedule.CrashDrain, Strategy.Sequenced, "Pass", "Contiguous")
    ];
}
