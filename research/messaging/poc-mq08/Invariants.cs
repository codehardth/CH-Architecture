public sealed record Decision(string Verdict, string Reason);
public sealed record Balance(int Units, int Cents);

// Audit every committed prefix. No knowledge of the selected fault or expected result.
public static class Invariants
{
    public static Balance Net(IEnumerable<Receipt> journal) => new(journal.Sum(r => r.Units), journal.Sum(r => r.Cents));

    public static Decision Evaluate(Trace trace)
    {
        if (trace.Frames.Length == 0 || trace.Journal.Length == 0 || trace.Frames[0].Step != Step.Start ||
            trace.Frames[^1].Receipts != trace.Journal.Length)
            return new("CheckFailed", "IncompleteTrace");

        var previous = 0;
        var cancelling = false;
        var phase = Phase.Open;
        foreach (var frame in trace.Frames)
        {
            if (frame.Receipts < previous || frame.Receipts > trace.Journal.Length)
                return new("CheckFailed", "InvalidCheckpoint");
            previous = frame.Receipts;
            var prefix = trace.Journal.Take(frame.Receipts).ToArray();
            if (prefix.Count(r => r.Units > 0) > 1) return new("Block", "RepeatedReserve");
            if (prefix.Count(r => r.Units < 0) > 1) return new("Block", "RepeatedRelease");
            if (prefix.Count(r => r.Cents > 0) > 1) return new("Block", "RepeatedCharge");
            if (prefix.Count(r => r.Cents < 0) > 1) return new("Block", "RepeatedRefund");
            var balance = Net(prefix);
            if (balance.Units < 0 || balance.Cents < 0) return new("Block", "UnbackedCompensation");

            if (frame.Step == Step.RefundReply && prefix.LastOrDefault(r => r.Op == Op.Refund)?.Notice == Notice.Refunded
                && frame.State.Funds != Funds.Refunded)
                return new("Block", "LostConfirmation");
            if (frame.Step == Step.ReleaseReply && prefix.LastOrDefault(r => r.Op == Op.Release)?.Notice == Notice.Released
                && frame.State.Stock != Stock.Released)
                return new("Block", "LostConfirmation");

            var next = Checkout.Status(frame.State);
            if (cancelling && !frame.State.Cancelling) return new("Block", "Reopened");
            if (phase is Phase.Confirmed or Phase.Cancelled && phase != next)
                return new("Block", "TerminalChanged");
            phase = next;
            cancelling |= frame.State.Cancelling;

            if (phase == Phase.Confirmed && balance != new Balance(2, 1200))
                return new("Block", "UnbackedSale");
            if (phase == Phase.Cancelled)
            {
                if (balance.Units != 0) return new("Block", "StockRetained");
                if (balance.Cents != 0) return new("Block", "MoneyRetained");
            }
        }
        var last = trace.Frames[^1].State;
        if (last.Stock == Stock.ReleaseFailed || last.Funds == Funds.RefundFailed)
            return new("Review", "CompensationFailed");
        return phase switch
        {
            Phase.Confirmed => new("Pass", "Sale"),
            Phase.Cancelled => new("Pass", "Balanced"),
            _ => new("Review", "AwaitingReply")
        };
    }
}
