namespace Phase3;

public sealed record Site(string Member, string File, int Line, int Column);
public sealed record PathEvidence(string Effect, Site[] Path);
public sealed record Decision(string Entry, string Scope, string Verdict, PathEvidence[] Evidence);

public static class Rules
{
    public static Decision Assess(string entry, string scope, PathEvidence[] evidence)
    {
        var forbidden = evidence.Any(e => e.Effect is "clock" or "id" or "write" or "captured-write" ||
            e.Effect == "io" && scope != "shell");
        var unknown = evidence.Any(e => e.Effect is "opaque" or "recursive" or "mutable-capture" or "mutable-field");
        return new(entry, scope, forbidden ? "block" : unknown ? "review" : "pass", evidence);
    }
}
