using Drift;
using Permissions;

public static class Controls
{
    // "before" holds the required read only. "after" adds an unapproved write.
    public static int Verify(Snapshot before, Snapshot after, Edge read, ExceptionGrant permit)
    {
        var day = permit.Through;
        Snapshot Inferred(Edge key) => after with
        {
            Facts = after.Facts.Select(f => f.Key == key ? f with { Observed = false } : f).ToArray()
        };
        (string Name, Result Actual, string Verdict, int Excess, int Missing)[] cases = [
            ("no reason", Audit.Evaluate(before, after, [read], [permit with { Reason = " " }], day), "CheckFailed", 0, 0),
            ("reversed dates", Audit.Evaluate(before, after, [read], [permit with { From = day + 1 }], day), "CheckFailed", 0, 0),
            ("first day", Audit.Evaluate(before, after, [read], [permit], permit.From), "Accepted", 0, 0),
            ("inferred write", Audit.Evaluate(before, Inferred(permit.Key), [read], [], day), "Review", 0, 0),
            ("inferred read", Audit.Evaluate(before, Inferred(read), [read], [permit], day), "Review", 0, 0),
            ("same revision while approved", Audit.Evaluate(after, after, [read], [permit], day), "Accepted", 0, 0),
            ("same revision after expiry", Audit.Evaluate(after, after, [read], [permit], day + 1), "Block", 1, 0)
        ];
        foreach (var (name, actual, verdict, excess, missing) in cases)
            if (actual.Verdict != verdict || actual.Excess.Length != excess || actual.Missing.Length != missing)
                throw new InvalidDataException("Control " + name);
        return cases.Length;
    }
}
