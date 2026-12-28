using Wolverine;

public sealed record OpenCheckout(Guid Id);
public sealed record Reply(Guid Id, Guid Subject, Notice Notice, int Tick, int Attempt = 1);
public sealed record StockJob(Guid Id, Op Operation, int Attempt = 1);
public sealed record PaymentJob(Guid Id, Op Operation, int Attempt = 1);

// A stable application key correlates replies across new transport envelopes.
// Keep terminal snapshots to test duplicates and late deliveries.
public sealed class CheckoutSaga : Saga
{
    public const int Deadline = 10;
    public Guid Id { get; set; }
    public State Current { get; set; } = new();
    public int Handled { get; set; }
    public int Issued { get; set; }
    public Rule Rule { get; set; }

    public static (CheckoutSaga, StockJob) Start(OpenCheckout open, Fixtures fixtures)
    {
        var start = Checkout.Begin();
        var saga = new CheckoutSaga
        {
            Id = open.Id, Current = start.State, Issued = 1, Rule = fixtures.Cases[open.Id].Rule
        };
        return (saga, new(open.Id, start.Command!.Value));
    }

    public OutgoingMessages Handle(Reply reply)
    {
        var next = Checkout.Decide(Current, reply.Notice, Id == reply.Subject, reply.Tick >= Deadline, reply.Attempt, Rule);
        Current = next.State;
        Handled++;
        if (next.Command == null) return [];
        Issued++;
        return [Job(next.Command.Value)];
    }

    private object Job(Op op) => op switch
    {
        Op.Release => new StockJob(Id, op, Current.ReleaseAttempt),
        Op.Charge => new PaymentJob(Id, op),
        Op.Refund => new PaymentJob(Id, op, Current.RefundAttempt),
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };
}

public sealed class InventoryHandler
{
    public static Task Handle(StockJob job, Participants ledger) => job.Operation is Op.Reserve or Op.Release
        ? ledger.Execute(job.Id, job.Operation, job.Attempt) : throw new InvalidOperationException("Wrong inventory operation");
}

public sealed class BillingHandler
{
    public static Task Handle(PaymentJob job, Participants ledger) => job.Operation is Op.Charge or Op.Refund
        ? ledger.Execute(job.Id, job.Operation, job.Attempt) : throw new InvalidOperationException("Wrong billing operation");
}
