using Drift;

namespace Permissions;

public sealed record ExceptionGrant(string Dataset, Edge Key, int From, int Through, string Owner, string Reason);
public sealed record Result(string Verdict, Delta Difference, Edge[] Excess, Edge[] Missing, Edge[] Accepted);

public static class Audit
{
    // An approval covers one exact grant. An unchanged excess remains a violation.
    public static Result Evaluate(Snapshot before, Snapshot after, Edge[] required, ExceptionGrant[] approvals, int day)
    {
        var delta = Evolution.Compare(before, after);
        if (delta.Verdict == "CheckFailed" ||
            approvals.Any(a => a.From > a.Through || string.IsNullOrWhiteSpace(a.Owner) || string.IsNullOrWhiteSpace(a.Reason)))
            return new("CheckFailed", delta, [], [], []);
        var observed = Evolution.Ordered(after.Facts.Where(f => f.Observed).Select(f => f.Key).ToArray());
        var optional = observed.Where(k => !required.Any(r => k == r)).ToArray();
        var accepted = optional.Where(k => approvals.Any(a => a.Dataset == after.Dataset && a.Key == k &&
            a.From <= day && day <= a.Through)).ToArray();
        var excess = optional.Where(k => !accepted.Any(a => a == k)).ToArray();
        var missing = required.Where(k => after.Sources.Any(s => s.Name == k.Source && s.Complete) &&
            !after.Facts.Any(f => f.Key == k)).ToArray();
        var verdict = excess.Length > 0 ? "Block" :
            missing.Length > 0 || delta.Verdict == "Review" ? "Review" :
            accepted.Length > 0 ? "Accepted" : "Pass";
        return new(verdict, delta, excess, missing, accepted);
    }
}
