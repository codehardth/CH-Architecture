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

    // Altered evidence. Each control names the exact result, so a rule cannot hide behind another one.
    public static int Controls(Sample clean, Sample durable, Sample buffered)
    {
        var pending = durable.Restart with { Claims = 0, Effects = 0, Units = 0, Finished = 0, Inbox = "Incoming" };
        var handled = pending with { Finished = 1, Inbox = "Handled" };
        (string Name, Sample Sample, Verdict Verdict, string[] Findings)[] controls = [
            // Broker counters and the backlog must agree with each other.
            Broken("parked delivery both held and acknowledged", clean with { Parked = clean.Parked with { Acknowledged = 1 } }),
            Broken("parked delivery counted twice", clean with { Parked = clean.Parked with { Delivered = 2 } }),
            Broken("message still ready while parked", clean with { Parked = clean.Parked with { Ready = 1 } }),
            Broken("redelivery before the kill", clean with { Parked = clean.Parked with { Redelivered = 1 } }),
            Broken("held delivery not returned", clean with { Requeued = 0 }),
            Broken("empty outbox", clean with { PendingOutbox = 0, Waiting = 1,
                Drained = clean.Drained with { Delivered = 3, Acknowledged = 3 } }),
            Broken("extra waiting message", clean with { Waiting = 3,
                Drained = clean.Drained with { Delivered = 5, Acknowledged = 5 } }),
            Broken("extra delivery", clean with { Drained = clean.Drained with { Delivered = 5, Acknowledged = 5 } }),
            Broken("ready after drain", clean with { Drained = clean.Drained with { Ready = 1 } }),
            Broken("unacknowledged after drain", clean with { Drained = clean.Drained with { Unacked = 1 } }),
            Broken("missing final ACK", clean with { Drained = clean.Drained with { Acknowledged = 3 } }),
            Broken("more redeliveries than deliveries", clean with { Drained = clean.Drained with { Redelivered = 5 } }),
            // Committed rows can only move forward, and work cannot finish before it is sent.
            Broken("completion before the kill", clean with { AtKill = clean.AtKill with { Finished = 1 } }),
            Broken("follow-up before the outage", clean with { AtKill = clean.AtKill with { FollowUps = 1 } }),
            Broken("effect lost at restart", clean with { AtKill = clean.AtKill with { Claims = 1, Effects = 1, Units = 2 },
                Restart = clean.Restart with { Effects = 0, Units = 0 } }),
            Broken("effect lost at reissue", clean with { FreshId = clean.FreshId with { Effects = 0 } }),
            Broken("units lost at reissue", clean with { FreshId = clean.FreshId with { Units = 1 } }),
            Broken("inbox row lost", durable with { SameId = durable.SameId with { Inbox = "None" } }),
            Broken("handled without a completion", durable with { Restart = durable.Restart with { Finished = 0 } }),
            Broken("reissue finished too early", clean with { SameId = clean.SameId with { ReissuedFinished = 1 } }),
            // Violations.
            ("backlog lost in the outage", clean with { Restored = 0, Waiting = 1,
                Drained = clean.Drained with { Delivered = 3, Acknowledged = 3, Redelivered = 0 } },
                Verdict.Block, ["BacklogChanged"]),
            ("wrong units at the kill", clean with { AtKill = clean.AtKill with { Units = 1 } }, Verdict.Block, ["WrongUnits"]),
            ("wrong units at restart", clean with { Restart = clean.Restart with { Units = 1 } }, Verdict.Block, ["WrongUnits"]),
            ("wrong units at replay", clean with { SameId = clean.SameId with { Units = 3 },
                FreshId = clean.FreshId with { Effects = 2, Units = 4 } }, Verdict.Block, ["DuplicateOnReissue", "WrongUnits"]),
            ("wrong units at reissue", clean with { FreshId = clean.FreshId with { Units = 3 } }, Verdict.Block, ["WrongUnits"]),
            ("late follow-up", clean with { Restart = clean.Restart with { FollowUps = 0, FollowUpFinished = 0 } },
                Verdict.Block, ["FollowUpFailure"]),
            ("duplicate follow-up", clean with { FreshId = clean.FreshId with { FollowUps = 2 } },
                Verdict.Block, ["FollowUpFailure"]),
            ("follow-up handled twice", clean with { FreshId = clean.FreshId with { FollowUpFinished = 2 } },
                Verdict.Block, ["FollowUpFailure"]),
            ("two effects before the kill", buffered with { AtKill = Twice(buffered.AtKill), Restart = Twice(buffered.Restart),
                SameId = Twice(buffered.SameId), FreshId = Twice(buffered.FreshId) }, Verdict.Block, ["DuplicateOnRestart"]),
            ("pending work handled without an effect", durable with { Restart = pending, SameId = handled,
                FreshId = handled with { ReissuedFinished = 1 } }, Verdict.Block, ["MissingAfterPending"]),
            ("pending work lost at reissue", durable with { Restart = pending, SameId = pending,
                FreshId = handled with { ReissuedFinished = 1 } }, Verdict.Block, ["MissingAfterPending"]),
            // Missing evidence that cannot pass.
            ("pending at restart", durable with { Restart = pending }, Verdict.Review, ["StillPending"]),
            ("never settled", durable with { Restart = pending, SameId = pending,
                FreshId = pending with { ReissuedFinished = 1 } }, Verdict.Review, ["StillPending"]),
            ("same ID never handled", buffered with { SameId = buffered.Restart,
                FreshId = buffered.Restart with { ReissuedFinished = 1 } }, Verdict.Review, ["ReplayNotObserved"]),
            ("new ID never handled", durable with { FreshId = durable.SameId }, Verdict.Review, ["ReplayNotObserved"])
        ];
        foreach (var (name, sample, verdict, findings) in controls)
        {
            var result = RecoveryPolicy.Evaluate(sample);
            if (result.Verdict != verdict || !result.Findings.SequenceEqual(findings))
                throw new InvalidOperationException($"Missed control {name}. Observed {result.Verdict} " +
                    string.Join(", ", result.Findings));
        }
        return controls.Length;

        static (string, Sample, Verdict, string[]) Broken(string name, Sample sample) =>
            (name, sample, Verdict.CheckFailed, ["InconsistentEvidence"]);
        static CommitState Twice(CommitState s) => s with { Effects = 2, Units = 4 };
    }
}
