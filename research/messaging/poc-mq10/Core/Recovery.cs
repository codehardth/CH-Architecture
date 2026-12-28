namespace Recovery;

// Only observations enter this policy. No listener mode, fault or protection strategy.
public sealed record CommitState(int Claims, int Effects, int Units, int Finished, string Inbox,
    int FollowUps, int FollowUpFinished, int ReissuedFinished);
public sealed record BrokerState(int Delivered, int Acknowledged, int Unacked, int Ready, int Redelivered);
public sealed record Sample(BrokerState Parked, CommitState AtKill, int Requeued, int PendingOutbox,
    int Restored, int Waiting, CommitState Restart, CommitState SameId, CommitState FreshId,
    BrokerState Drained);

public enum Verdict { Pass, Block, Review, CheckFailed }
public sealed record Assessment(Verdict Verdict, string Custody, string[] Findings);

public static class RecoveryPolicy
{
    // ACK, pending work and a successful business commit are independent facts.
    public static Assessment Evaluate(Sample s)
    {
        var held = s.Parked;
        var end = s.Drained;
        var kill = s.AtKill;
        var custody = held.Unacked == 1 ? "Broker" : kill.Inbox == "Incoming" ? "Inbox" :
            kill.Effects > 0 ? "Committed" : "None";
        if (held.Delivered != 1 || held.Ready != 0 || held.Redelivered != 0 ||
            held.Acknowledged is not (0 or 1) || held.Unacked + held.Acknowledged != 1 ||
            s.Requeued != held.Unacked || s.PendingOutbox != 1 || s.Restored < 0 ||
            s.Waiting != s.Restored + s.PendingOutbox || end.Delivered != s.Waiting + 2 ||
            end.Ready != 0 || end.Unacked != 0 || end.Acknowledged != end.Delivered ||
            end.Redelivered < 0 || end.Redelivered > end.Delivered ||
            kill.Inbox is not ("None" or "Incoming") || kill.Finished != 0 ||
            kill.FollowUps != 0 || kill.FollowUpFinished != 0 || kill.ReissuedFinished != 0 ||
            s.Restart.ReissuedFinished != 0 || s.SameId.ReissuedFinished != 0 ||
            !Valid(kill) || !Advances(kill, s.Restart) || !Advances(s.Restart, s.SameId) ||
            !Advances(s.SameId, s.FreshId))
            return new(Verdict.CheckFailed, custody, ["InconsistentEvidence"]);

        string?[] checks = [
            custody == "None" ? "NoRecoverableCopy" : null,
            kill.Claims > 0 && kill.Effects == 0 ? "ClaimWithoutEffect" : null,
            s.Requeued != s.Restored ? "BacklogChanged" : null,
            s.Restart.Effects == 0 && s.Restart.Inbox != "Incoming" ? "MissingOnRestart" : null,
            s.Restart.Inbox == "Incoming" && (Lost(s.SameId) || Lost(s.FreshId)) ? "MissingAfterPending" : null,
            s.Restart.Effects > 1 ? "DuplicateOnRestart" : null,
            s.SameId.Effects > 1 && s.SameId.Effects > s.Restart.Effects ? "DuplicateOnReplay" : null,
            s.FreshId.Effects > 1 && s.FreshId.Effects > s.SameId.Effects ? "DuplicateOnReissue" : null,
            !Healthy(s.Restart) || !Healthy(s.SameId) || !Healthy(s.FreshId) ? "FollowUpFailure" : null,
            !Balanced(kill) || !Balanced(s.Restart) || !Balanced(s.SameId) || !Balanced(s.FreshId)
                ? "WrongUnits" : null
        ];
        var issues = checks.OfType<string>().ToArray();
        if (issues.Length > 0) return new(Verdict.Block, custody, issues);

        // A handled inbox row suppresses the same ID. Any other replay must reach the handler to prove anything.
        var replayed = s.SameId.Inbox != "None" || s.SameId.Finished > s.Restart.Finished;
        string?[] open = [
            s.Restart.Inbox == "Incoming" || s.SameId.Inbox == "Incoming" || s.FreshId.Inbox == "Incoming"
                ? "StillPending" : null,
            !replayed || s.FreshId.ReissuedFinished == 0 ? "ReplayNotObserved" : null
        ];
        var review = open.OfType<string>().ToArray();
        return new(review.Length > 0 ? Verdict.Review : Verdict.Pass, custody, review);
    }

    private static bool Valid(CommitState s) => s.Claims >= 0 && s.Effects >= 0 && s.Units >= 0 &&
        s.Finished >= 0 && s.FollowUps >= 0 && s.FollowUpFinished >= 0 && s.ReissuedFinished >= 0 &&
        (s.Inbox is "None" or "Incoming" || s.Inbox == "Handled" && s.Finished > 0);

    private static bool Advances(CommitState a, CommitState b) => Valid(b) && b.Claims >= a.Claims &&
        b.Effects >= a.Effects && b.Units >= a.Units && b.Finished >= a.Finished &&
        b.FollowUps >= a.FollowUps && b.FollowUpFinished >= a.FollowUpFinished &&
        b.ReissuedFinished >= a.ReissuedFinished && (a.Inbox, b.Inbox) switch
        {
            ("None", "None") or ("Handled", "Handled") or ("Incoming", "Incoming" or "Handled") => true,
            _ => false
        };

    private static bool Lost(CommitState state) => state.Effects == 0 && state.Inbox != "Incoming";
    private static bool Balanced(CommitState state) => state.Units == 2L * state.Effects;
    private static bool Healthy(CommitState state) => state.FollowUps == 1 && state.FollowUpFinished == 1;
}
