using System.Collections.Concurrent;
using Wolverine;

public sealed record OpenCheckout(Guid Id);
public sealed record Reply(Guid Id, Guid Subject, Notice Notice, int Tick, int Attempt = 1);
public sealed record StockJob(Guid Id, Op Operation, int Attempt = 1);
public sealed record PaymentJob(Guid Id, Op Operation, int Attempt = 1);

// Parks one reply after Wolverine has loaded the saga. A competing reply can then
// commit first, so the parked handler finishes with a stale version.
public sealed class Hold(Notice notice)
{
    public Notice Notice => notice;
    public int Calls;
    public TaskCompletionSource Parked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class Holds
{
    public ConcurrentDictionary<Guid, Hold> Active { get; } = new();

    public async Task Enter(Reply reply)
    {
        if (!Active.TryGetValue(reply.Id, out var hold) || hold.Notice != reply.Notice) return;
        if (Interlocked.Increment(ref hold.Calls) > 1) return;
        hold.Parked.TrySetResult();
        await hold.Release.Task.WaitAsync(TimeSpan.FromSeconds(90));
    }
}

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

    public async Task<OutgoingMessages> Handle(Reply reply, Holds holds)
    {
        await holds.Enter(reply);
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
