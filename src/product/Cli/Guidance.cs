namespace ChArch;

// A compact observation crosses the adapter boundary. Only the presentation needs examples.
internal sealed record ClockSite(string Member, string Operation);

internal sealed record Guidance(string Category, string Member, string Operation, string Evidence,
    string PossibleImpact, string SuggestedFix, string Example, string SuggestedTest)
{
    // Reports may predate this optional extension. If present it must be
    // complete and correspond to a supported clock operation on FC012.
    public bool ValidFor(Diagnostic finding) =>
        finding is { Id: "FC012", Severity: "error" } && Category == "clock-read" &&
        Operation is "System.DateTime.Now" or "System.DateTime.UtcNow" or "System.DateTime.Today"
            or "System.DateTimeOffset.Now" or "System.DateTimeOffset.UtcNow" &&
        // FC012 also covers unrelated effects. Match the existing operation prefix
        // without depending on the remediation text that follows it.
        finding.Message.StartsWith($"Restricted API: {Operation}. ", StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(Member) && !string.IsNullOrWhiteSpace(Evidence) &&
        !string.IsNullOrWhiteSpace(PossibleImpact) && !string.IsNullOrWhiteSpace(SuggestedFix) &&
        !string.IsNullOrWhiteSpace(Example) && !string.IsNullOrWhiteSpace(SuggestedTest);

    public static Diagnostic Enrich(Diagnostic diagnostic)
    {
        if (diagnostic.Clock is not { } site) return diagnostic;
        var advice = diagnostic.Id == "FC012" ? ForClock(site) : null;
        return diagnostic with { Clock = null, Guidance = advice };
    }

    private static Guidance? ForClock(ClockSite site)
    {
        const string evidence = "Roslyn resolved a static property read of the system clock in this member.";
        return site.Operation switch
        {
            "System.DateTime.UtcNow" or "System.DateTimeOffset.UtcNow" =>
                new("clock-read", site.Member, site.Operation, evidence,
                    "Identical inputs may produce different results when the UTC instant changes.",
                    "Read UTC in the Shell when each decision runs. Pass that instant into Core using the caller's time type.",
                    ExampleFor(site, "nowUtc"), TestFor(site)),
            "System.DateTime.Now" or "System.DateTimeOffset.Now" =>
                new("clock-read", site.Member, site.Operation, evidence,
                    "The result may depend on the host time zone or offset as well as the instant.",
                    "Confirm the required time zone and offset with the caller. Resolve local time in the Shell and pass it into Core.",
                    ExampleFor(site, "localNow"),
                    TestFor(site) + " Replay the same instant under two zone settings using the same business zone."),
            "System.DateTime.Today" =>
                new("clock-read", site.Member, site.Operation, evidence,
                    "The host calendar date may differ from the business date near midnight.",
                    "Confirm the business time zone. Derive its calendar date in the Shell and pass the date into Core.",
                    "static bool IsDue(DateOnly due, DateOnly businessDate) => businessDate >= due;",
                    "Test the instant before local midnight and midnight itself, including a case where the UTC date differs."),
            _ => null
        };
    }

    private static bool WithOffset(ClockSite site) =>
        site.Operation.StartsWith("System.DateTimeOffset.", StringComparison.Ordinal);

    private static string ExampleFor(ClockSite site, string parameter) => WithOffset(site)
        ? $"static (int Id, DateTimeOffset CreatedAt) Create(int id, DateTimeOffset {parameter}) => (id, {parameter});"
        : $"static bool IsDue(DateTime cutoff, DateTime {parameter}) => {parameter} >= cutoff;";

    private static string TestFor(ClockSite site) => WithOffset(site)
        ? "Pass a fixed instant twice. Verify the returned timestamp preserves both the instant and the supplied offset."
        : "Test one tick before, at and one tick after the cutoff. For this inclusive example expect false, true, true.";
}
