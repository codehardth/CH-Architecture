public enum Strategy { Blind, ReadThenWrite, SkipGap, Sequenced }
public enum ActionKind { Apply, Ignore, Wait }
public sealed record OrderEvent(string OrderId, int Version, string Event, int Units);
public sealed record History(int Version, int[] Effects, int[] Pending, int Conflicts, int? PaidUnits);
public sealed record Decision(string Verdict, string Reason);

// All decisions use values. No transport, database, retry or clock access here.
public static class Policy
{
    public static ActionKind Next(int current, int incoming) =>
        incoming <= current ? ActionKind.Ignore :
        incoming == current + 1 ? ActionKind.Apply : ActionKind.Wait;

    public static Decision Evaluate(Strategy strategy, uint consumers, History history)
    {
        if (consumers == 0) return new("CheckFailed", "NoConsumerEvidence");
        if (history.Conflicts > 0) return new("Block", "ConflictingPayload");
        if (history.Effects.Distinct().Count() != history.Effects.Length)
            return new("Block", "DuplicateEffect");
        if (!history.Effects.SequenceEqual(Enumerable.Range(1, history.Effects.Length)))
            return new("Block", "OutOfOrder");
        if (history.Version != history.Effects.Length || history.PaidUnits != (history.Version >= 2 ? 1 : (int?)null))
            return new("Block", "StateMismatch");
        if (history.Pending.Length != 0)
        {
            if (history.Pending.Any(v => Next(history.Version, v) != ActionKind.Wait))
                return new("Block", "StalledWork");
            return new("Review", "MissingPredecessor");
        }
        // This fixture requires a complete Created -> Paid -> Shipped lifecycle.
        if (history.Version != 3) return new("Block", "MissingEffect");
        return strategy switch
        {
            Strategy.Blind when consumers > 1 => new("Review", "ConcurrentUnconditionalWrite"),
            Strategy.Blind => new("Review", "UnconditionalWrite"),
            Strategy.ReadThenWrite => new("Review", "NonAtomicCheck"),
            Strategy.SkipGap => new("Review", "NoGapRecovery"),
            Strategy.Sequenced => new("Pass", "Contiguous"),
            _ => throw new ArgumentOutOfRangeException(nameof(strategy))
        };
    }
}
