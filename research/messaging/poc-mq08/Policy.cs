// Pure checkout protocol. The shell supplies correlations and deadline observations.
public enum Stock { Pending, Held, Unavailable, Releasing, Released, ReleaseFailed }
public enum Funds { Idle, Pending, Captured, Declined, Refunding, Refunded, RefundFailed }
public enum Phase { Open, Confirmed, Compensating, Cancelled }
public enum Op { Reserve, Charge, Release, Refund }
public enum Notice
{
    Reserved, Unavailable, Charged, Declined, Released, Refunded,
    ReleaseFailed, RefundFailed, Deadline, Redrive
}

// Each non-standard rule enables one broken control in the experiment.
public enum Rule { Guarded, AssumeDecline, SkipRelease, SkipRefund, Reopen, RepeatEffects, AcceptForeign, Unfenced }
public sealed record State(Stock Stock = Stock.Pending, Funds Funds = Funds.Idle,
    bool Cancelling = false, int ForeignRejected = 0, int ReleaseAttempt = 1, int RefundAttempt = 1);
public sealed record Change(State State, Op? Command = null);

public static class Checkout
{
    public static Phase Status(State state) => state.Cancelling
        ? state.Stock is Stock.Unavailable or Stock.Released &&
          state.Funds is Funds.Idle or Funds.Declined or Funds.Refunded
            ? Phase.Cancelled : Phase.Compensating
        : state is { Stock: Stock.Held, Funds: Funds.Captured } ? Phase.Confirmed : Phase.Open;

    public static Change Begin() => new(new State(), Op.Reserve);

    public static Change Decide(State state, Notice notice, bool sameOrder, bool due, int attempt, Rule rule)
    {
        if (!sameOrder && rule != Rule.AcceptForeign)
            return new(state with { ForeignRejected = state.ForeignRejected + 1 });
        if (Status(state) is Phase.Confirmed or Phase.Cancelled) return new(state);

        if (rule != Rule.Unfenced && (notice switch
        {
            Notice.ReleaseFailed or Notice.Released => attempt != state.ReleaseAttempt,
            Notice.RefundFailed or Notice.Refunded => attempt != state.RefundAttempt,
            _ => false
        })) return new(state);

        return notice switch
        {
            Notice.Reserved when state.Stock == Stock.Pending =>
                state.Cancelling ? Release(state with { Stock = Stock.Held }, rule)
                    : new(state with { Stock = Stock.Held, Funds = Funds.Pending }, Op.Charge),
            Notice.Unavailable when state.Stock == Stock.Pending =>
                new(state with { Stock = Stock.Unavailable, Cancelling = true }),
            Notice.Declined when state.Funds == Funds.Pending =>
                Release(state with { Funds = Funds.Declined, Cancelling = true }, rule),
            Notice.Charged when state.Funds == Funds.Pending =>
                Captured(state, rule),
            Notice.Deadline when due && !state.Cancelling =>
                Release(state with
                {
                    Cancelling = true,
                    Funds = rule == Rule.AssumeDecline && state.Funds == Funds.Pending
                        ? Funds.Declined : state.Funds
                }, rule),
            Notice.Released when state.Stock == Stock.Releasing => new(state with { Stock = Stock.Released }),
            Notice.Refunded when state.Funds == Funds.Refunding => new(state with { Funds = Funds.Refunded }),
            Notice.ReleaseFailed when state.Stock == Stock.Releasing => new(state with { Stock = Stock.ReleaseFailed }),
            Notice.RefundFailed when state.Funds == Funds.Refunding => new(state with { Funds = Funds.RefundFailed }),
            Notice.Redrive when state.Stock == Stock.ReleaseFailed =>
                new(state with { Stock = Stock.Releasing, ReleaseAttempt = state.ReleaseAttempt + 1 }, Op.Release),
            Notice.Redrive when state.Funds == Funds.RefundFailed =>
                new(state with { Funds = Funds.Refunding, RefundAttempt = state.RefundAttempt + 1 }, Op.Refund),
            _ => new(state)
        };
    }

    private static Change Release(State state, Rule rule)
    {
        if (state.Stock != Stock.Held) return new(state);
        return rule == Rule.SkipRelease ? new(state with { Stock = Stock.Released })
            : new(state with { Stock = Stock.Releasing }, Op.Release);
    }

    private static Change Captured(State state, Rule rule)
    {
        if (!state.Cancelling) return new(state with { Funds = Funds.Captured });
        if (rule == Rule.Reopen)
            return new(state with { Funds = Funds.Captured, Stock = Stock.Held, Cancelling = false });
        return rule == Rule.SkipRefund ? new(state with { Funds = Funds.Refunded })
            : new(state with { Funds = Funds.Refunding }, Op.Refund);
    }
}
