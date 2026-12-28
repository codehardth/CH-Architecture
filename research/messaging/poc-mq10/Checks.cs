using Recovery;

// Expected counts are independent of the handler implementation and of the policy.
public static class Checks
{
    private sealed record Expect(int Restart, int Replay, int Reissue, params string[] Findings);

    private static readonly Expect[] Matrix = [
        // Inline
        new(1, 2, 3, "DuplicateOnReplay", "DuplicateOnReissue"),
        new(1, 1, 2, "DuplicateOnReissue"),
        new(1, 1, 1),
        new(2, 3, 4, "DuplicateOnRestart", "DuplicateOnReplay", "DuplicateOnReissue"),
        new(1, 1, 2, "DuplicateOnReissue"),
        new(1, 1, 1),
        new(0, 0, 0, "ClaimWithoutEffect", "MissingOnRestart"),
        // Durable
        new(1, 1, 2, "DuplicateOnReissue"),
        new(1, 1, 2, "DuplicateOnReissue"),
        new(1, 1, 1),
        new(2, 2, 3, "DuplicateOnRestart", "DuplicateOnReissue"),
        new(1, 1, 2, "DuplicateOnReissue"),
        new(1, 1, 1),
        new(0, 0, 0, "ClaimWithoutEffect", "MissingOnRestart"),
        // Buffered
        new(0, 1, 2, "NoRecoverableCopy", "MissingOnRestart", "DuplicateOnReissue"),
        new(0, 1, 2, "NoRecoverableCopy", "MissingOnRestart", "DuplicateOnReissue"),
        new(0, 1, 1, "NoRecoverableCopy", "MissingOnRestart"),
        new(1, 2, 3, "DuplicateOnReplay", "DuplicateOnReissue"),
        new(1, 1, 2, "DuplicateOnReissue"),
        new(1, 1, 1),
        new(0, 0, 0, "NoRecoverableCopy", "ClaimWithoutEffect", "MissingOnRestart")
    ];

    public static void Verify(Scenario c, Sample s, Assessment result)
    {
        var expected = Matrix[c.Slot - 1];
        var durable = c.Listener == Listener.Durable;
        var unacked = c.Listener == Listener.Inline ? 1 : 0;
        var committed = c.Boundary == Boundary.AfterCommit ? 1 : 0;
        var first = c.Listener == Listener.Buffered ? 0 : 1;
        var replay = first + (durable ? 0 : 1);
        var claims = c.Boundary == Boundary.ClaimOnly ? 1 : c.Guard == Guard.None ? 0 : committed;
        var held = new BrokerState(1, 1 - unacked, unacked, 0, 0);
        var kill = new CommitState(claims, committed, 2 * committed, 0, durable ? "Incoming" : "None", 0, 0, 0);
        var drained = new BrokerState(3 + unacked, 3 + unacked, 0, 0, unacked);
        CommitState After(int effects, int finished, int fresh) => new(c.Guard == Guard.None ? 0 :
            c.Boundary == Boundary.ClaimOnly ? 1 : effects, effects, 2 * effects, finished,
            durable ? "Handled" : "None", 1, 1, fresh);
        var target = new Sample(held, kill, unacked, 1, unacked, unacked + 1,
            After(expected.Restart, first, 0), After(expected.Replay, replay, 0),
            After(expected.Reissue, replay, 1), drained);
        var custody = unacked == 1 ? "Broker" : durable ? "Inbox" : committed == 1 ? "Committed" : "None";
        var verdict = expected.Findings.Length == 0 ? Verdict.Pass : Verdict.Block;
        if (s != target || result.Custody != custody || result.Verdict != verdict ||
            !result.Findings.SequenceEqual(expected.Findings))
            throw new InvalidOperationException($"Unexpected {c}. Observed {s} / {result.Verdict} " +
                $"{string.Join(", ", result.Findings)}. Expected {target} / {verdict}");
    }

    public static void Controls(Sample clean, Sample durable)
    {
        static void ExpectResult(Sample sample, Verdict verdict, string code)
        {
            var result = RecoveryPolicy.Evaluate(sample);
            if (result.Verdict != verdict || !result.Findings.Contains(code))
                throw new InvalidOperationException($"Missed control {code}");
        }

        ExpectResult(clean with { Parked = clean.Parked with { Acknowledged = 1 } },
            Verdict.CheckFailed, "InconsistentEvidence");
        ExpectResult(clean with { PendingOutbox = 0 }, Verdict.CheckFailed, "InconsistentEvidence");
        ExpectResult(clean with { Drained = clean.Drained with { Unacked = 1 } },
            Verdict.CheckFailed, "InconsistentEvidence");
        ExpectResult(clean with { FreshId = clean.FreshId with { Units = 3 } }, Verdict.Block, "WrongUnits");
        ExpectResult(clean with { FreshId = clean.FreshId with { FollowUps = 2 } }, Verdict.Block, "FollowUpFailure");
        ExpectResult(clean with { FreshId = clean.FreshId with { Effects = 0 } },
            Verdict.CheckFailed, "InconsistentEvidence");
        ExpectResult(durable with { Restart = durable.Restart with { Inbox = "Incoming" } },
            Verdict.Review, "StillPending");
        ExpectResult(durable with { SameId = durable.SameId with { Inbox = "None" } },
            Verdict.CheckFailed, "InconsistentEvidence");
    }
}
