using Drift;
using Permissions;

namespace History;

public sealed record Risk(Edge Key, string State, string Disposition, string FirstSeen, int Episodes);
public sealed record Step(string Revision, string Verdict, bool PolicyEdited, Result Assessment, Risk[] Risks);
public sealed record Frame(Snapshot Snapshot, string Parent, int Day, bool PolicyEdited);

public static class Timeline
{
    // A disappearance resolves an episode only when the source actually covered it.
    private static Risk Advance(Edge key, Risk? last, Frame frame, Result decision, ExceptionGrant[] ledger)
    {
        var snapshot = frame.Snapshot;
        var present = snapshot.Facts.Any(f => f.Key == key && f.Observed);
        var closed = last == null || last.State == "Resolved";
        var first = last?.FirstSeen ?? snapshot.Revision;
        var count = last?.Episodes ?? 0;
        if (!present)
        {
            var confirmed = snapshot.Sources.Any(s => s.Name == key.Source && s.Complete)
                && !snapshot.Facts.Any(f => f.Key == key);
            return closed || confirmed ? new(key, "Resolved", "Closed", first, count)
                : new(key, "Unconfirmed", "Unknown", first, count);
        }
        var status = decision.Accepted.Any(x => x == key) ? "Accepted" :
            ledger.Any(a => a.Dataset == snapshot.Dataset && a.Key == key && a.Through < frame.Day)
                ? "Expired" : "Unapproved";
        // The first capture, or one after a gap, finds a risk without showing which revision added it.
        var added = decision.Difference.Changes.Any(c => c.Key == key && c.Kind == "Added");
        return new(key, last == null ? added ? "Introduced" : "FirstObserved" : closed ? "Reopened" : "Continued",
            status, first, count + (closed ? 1 : 0));
    }

    public static Step[] Trace(Frame[] frames, Edge[] required, ExceptionGrant[] ledger)
    {
        if (frames.Length < 2 || frames[0].Parent != "" || frames[0].PolicyEdited) return [];
        Step[] steps = [];
        Risk[] risks = [];
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            var now = frame.Snapshot;
            var last = frames[i == 0 ? 0 : i - 1];
            var prior = last.Snapshot;
            // The same revision may be evaluated again on a later day. Any other repeat is not a history.
            var valid = i == 0 || (now.Revision == prior.Revision
                ? frame.Parent == last.Parent && frame.PolicyEdited == last.PolicyEdited && frame.Day > last.Day
                : frame.Parent == prior.Revision && frame.Day >= last.Day &&
                    !frames.Take(i).Any(f => f.Snapshot.Revision == now.Revision));
            if (!valid) return [];
            var result = Audit.Evaluate(prior, now, required, ledger, frame.Day);
            if (result.Verdict == "CheckFailed") return [];
            var keys = Evolution.Ordered(risks.Select(r => r.Key).Concat(result.Accepted).Concat(result.Excess).ToArray());
            var previous = risks;
            risks = keys.Select(k => Advance(k, previous.SingleOrDefault(r => r.Key == k), frame, result, ledger)).ToArray();
            var verdict = frame.PolicyEdited ? "Block" : result.Verdict;
            steps = [.. steps, new Step(now.Revision, verdict, frame.PolicyEdited, result, risks)];
        }
        return steps;
    }
}
