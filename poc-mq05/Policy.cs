// These are observed values. No framework, clock, network or database calls enter this policy.
public sealed record Counters(int Deliveries, int Acks, int Unacked, int Ready, int Redelivered);

public sealed record Facts(Counters? Parked, string? ParkedInbox, Counters Settled,
    int Received, int Calls, int Failures, bool Reserved, string? FinalInbox,
    bool BrokerRejected, bool BrokerCopied, string? StoredException);

public static class Policy
{
    // One initial attempt plus two retries for transient failures. No retries for invalid requests.
    public static Violation Evaluate(Scenario test, Facts facts, bool followup)
    {
        var durable = test.Mode == Listener.Durable;
        var invalid = test.Fault is Failure.Permanent or Failure.RetryPermanent or Failure.Drop;
        const int budget = 3;
        var calls = facts.Calls;
        var expectedCalls = invalid ? 1 : Math.Min(budget, test.Failures + 1);
        var expectedFailures = invalid ? calls : Math.Min(calls, test.Failures);
        if (facts.Received != 1 || calls < 1 || facts.Failures != expectedFailures ||
            calls != facts.Failures + (facts.Reserved ? 1 : 0))
            throw new InvalidOperationException($"Incomplete execution evidence for {test.Name}");

        // Recovery counters are deltas from the terminal sample of the previous message.
        var redelivered = test.Requeued ? 1 : 0;
        var expectedAck = facts.BrokerRejected ? 0 : 1;
        if (facts.Settled != new Counters(1, expectedAck, 0, 0, redelivered) ||
            // Wolverine also marks a durable row Handled after publishing its failed message to RabbitMQ.
            facts.FinalInbox != (durable && (facts.Reserved || facts.BrokerCopied) ? "Handled" : null))
            throw new InvalidOperationException($"Unexpected settlement for {test.Name}");

        var early = false;
        if (followup)
        {
            if (facts.Parked != null || facts.ParkedInbox != null || !facts.Reserved || calls != 1)
                throw new InvalidOperationException("The listener did not recover");
        }
        else
        {
            var ack = test.Mode == Listener.Inline ? 0 : 1;
            if (facts.Parked != new Counters(1, ack, 1 - ack, 0, redelivered) ||
                facts.ParkedInbox != (durable ? "Incoming" : null))
                throw new InvalidOperationException($"Unexpected ownership at handler entry for {test.Name}");
            early = facts.Parked.Acks == 1 && facts.ParkedInbox == null;
        }

        var stored = facts.StoredException != null;
        var outcomes = new[] { facts.Reserved, facts.BrokerRejected, facts.BrokerCopied, stored }.Count(x => x);
        var lost = outcomes == 0;
        // Inline can still reject the delivery. The other modes have already acknowledged it and publish a copy.
        var inline = test.Mode == Listener.Inline;
        if (outcomes > 1 || stored && test.UsesRabbitLetters ||
            facts.BrokerRejected && !(inline && test.UsesRabbitLetters) ||
            facts.BrokerCopied && (inline || !test.UsesRabbitLetters))
            throw new InvalidOperationException($"Contradictory outcomes for {test.Name}");

        // Each control changes exactly one property. Additional violations must fail the run.
        var mismatch = calls != expectedCalls;
        if (early && !mismatch && !lost) return Violation.EarlyAck;
        if (lost && !mismatch && invalid) return Violation.LostPoison;
        if (early || lost) throw new InvalidOperationException($"Unexpected loss or early ACK for {test.Name}");
        if (calls > expectedCalls) return invalid ? Violation.RetriedPermanent : Violation.ExtraAttempt;
        if (calls < expectedCalls) return Violation.ShortBudget;
        return Violation.None;
    }
}
