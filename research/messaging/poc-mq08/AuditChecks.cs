// Synthetic histories probe the verifier itself. They never enter the live matrix.
public static class AuditChecks
{
    public static void Run()
    {
        var reserve = new Receipt(Op.Reserve, Notice.Reserved, 2, 0, false, 1);
        var charge = new Receipt(Op.Charge, Notice.Charged, 0, 1200, false, 1);
        var release = new Receipt(Op.Release, Notice.Released, -2, 0, false, 1);
        var refund = new Receipt(Op.Refund, Notice.Refunded, 0, -1200, false, 1);
        var start = new Frame(Step.Start, new State(), 1);
        var sale = new Frame(Step.PaymentReply, new State(Stock.Held, Funds.Captured), 2);
        var closed = new Frame(Step.RefundReply, new State(Stock.Released, Funds.Refunded, true), 4);

        static void Expect(Frame[] frames, Receipt[] entries, string status, string reason)
        {
            var observed = Invariants.Evaluate(new("audit-probe", frames, entries));
            if (observed != new Decision(status, reason))
                throw new InvalidOperationException($"Audit probe {reason} returned {observed}");
        }

        Expect([], [], "CheckFailed", "IncompleteTrace");
        Expect([start, sale], [reserve], "CheckFailed", "IncompleteTrace");
        Expect([start, sale with { Receipts = 3 }, sale], [reserve, charge], "CheckFailed", "InvalidCheckpoint");
        Expect([start, sale], [reserve, reserve], "Block", "RepeatedReserve");
        Expect([start, sale], [reserve, refund], "Block", "UnbackedCompensation");
        Expect([start, sale, closed], [reserve, charge, release, refund], "Block", "TerminalChanged");
        // A zero balance at the end cannot repair a premature terminal decision.
        Expect([start, closed with { Step = Step.ReleaseReply, Receipts = 3 }, closed],
            [reserve, charge, release, refund], "Block", "MoneyRetained");
    }
}
