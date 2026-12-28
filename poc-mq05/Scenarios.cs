public enum Listener { Inline, Durable, Buffered }
public enum Failure { Transient, Permanent, RetryPermanent, TooFew, TooMany, Drop }
public enum Violation { None, EarlyAck, RetriedPermanent, ShortBudget, ExtraAttempt, LostPoison }
public record Scenario(string Name, Listener Mode, Failure Fault = Failure.Transient, int Failures = 0,
    Violation Control = Violation.None, bool Requeued = false, bool? NativeLetters = null)
{
    // The dead-letter setting is independent of the listener mode. By default only Inline cases use RabbitMQ.
    public bool UsesRabbitLetters => NativeLetters ?? Mode == Listener.Inline;
    public bool ExpectsRabbitLetter => UsesRabbitLetters && (Fault == Failure.Permanent || Failures >= 3);
    public bool ExpectsReject => Mode == Listener.Inline && ExpectsRabbitLetter;

    public static Scenario[] All() =>
    [
        new("inline success", Listener.Inline),
        new("durable success", Listener.Durable),
        new("buffer only", Listener.Buffered, Control: Violation.EarlyAck),
        new("inline recovery", Listener.Inline, Failures: 1),
        new("durable last attempt", Listener.Durable, Failures: 2),
        new("inline exhausted", Listener.Inline, Failures: 3),
        new("durable exhausted", Listener.Durable, Failures: 3),
        new("inline invalid", Listener.Inline, Failure.Permanent),
        new("durable invalid", Listener.Durable, Failure.Permanent),
        new("retry invalid", Listener.Durable, Failure.RetryPermanent, Control: Violation.RetriedPermanent),
        new("stop early", Listener.Durable, Failure.TooFew, 2, Violation.ShortBudget),
        new("over budget", Listener.Inline, Failure.TooMany, 4, Violation.ExtraAttempt),
        new("discard invalid", Listener.Inline, Failure.Drop, Control: Violation.LostPoison),
        new("broker redelivery", Listener.Durable, Requeued: true),
        // Swap the dead-letter setting. Buffered cases still acknowledge before any durable record exists.
        new("inline invalid, stored", Listener.Inline, Failure.Permanent, NativeLetters: false),
        new("durable invalid, native", Listener.Durable, Failure.Permanent, NativeLetters: true),
        new("buffered invalid, stored", Listener.Buffered, Failure.Permanent, Control: Violation.EarlyAck),
        new("buffered invalid, native", Listener.Buffered, Failure.Permanent, Control: Violation.EarlyAck, NativeLetters: true)
    ];
}

public record Reserve(int Units);

public sealed class Probe(Scenario test, string queue, int index)
{
    public Guid Id { get; } = Guid.NewGuid();
    public int Index { get; } = index;
    public string Queue { get; } = queue;
    public Scenario Case { get; } = test;
    public int Received;
    public int Calls;
    public int Failures;
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
