using System.Collections.Immutable;

namespace PureContracts;

public enum Verdict { Verified, Violation, Unverified }

/// <summary>What a reader has to act on. Detail is an operation for a violation and a policy message for a gap.</summary>
public static class Assessment
{
    /// <summary>
    /// The declaration never decides anything. A confirmed effect wins over a gap, and both stay in the report.
    /// Only a body with neither is verified.
    /// </summary>
    public static Verdict Decide(bool hasBody, int confirmed, int open) =>
        confirmed > 0 ? Verdict.Violation : !hasBody || open > 0 ? Verdict.Unverified : Verdict.Verified;
}
