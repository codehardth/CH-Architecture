using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ChArch;

// A compact observation crosses the adapter boundary. Only the presentation needs examples.
internal sealed record FindingSite(string Category, string Member, string Operation)
{
    // The analyzer separates declarations only to choose the evidence text.
    [JsonIgnore] public string Kind => Category == "mutable-static-declaration" ? "mutable-global-state" : Category;
    [JsonIgnore] public bool IsWrite => Category.EndsWith("-write", StringComparison.Ordinal);
}

internal sealed record Guidance(string Category, string Member, string Operation, string Evidence,
    string PossibleImpact, string SuggestedFix, string Example, string SuggestedTest)
{
    // Reject mismatched rule, operation and category at the report boundary. The
    // analyzer selects the category from symbols, never by parsing this message.
    public bool ValidFor(Diagnostic finding)
    {
        if (new[] { Member, Operation, Evidence, PossibleImpact, SuggestedFix, Example, SuggestedTest }
            .Any(string.IsNullOrWhiteSpace)) return false;
        bool Matches(string reason) =>
            finding.Message.StartsWith($"{reason}: {Operation}. ", StringComparison.Ordinal);
        if (Category == "unresolved-call")
            return finding is { Id: "FC012U", Severity: "warning" or "error" } &&
                Matches("Runtime dispatch") && Operation.EndsWith(')');
        if (finding is not { Id: "FC012", Severity: "error" }) return false;
        return Category switch
        {
            "clock-read" => Matches("Restricted API") &&
                Operation is "System.DateTime.Now" or "System.DateTime.UtcNow" or "System.DateTime.Today"
                    or "System.DateTimeOffset.Now" or "System.DateTimeOffset.UtcNow",
            "id-generation" => Matches("Restricted API") &&
                Operation is "System.Guid.NewGuid()" or "System.Guid.CreateVersion7()" or
                    "System.Guid.CreateVersion7(System.DateTimeOffset)",
            "randomness" => Matches("Restricted API") && Operation is
                "System.Random.Next()" or "System.Random.Next(int)" or "System.Random.Next(int, int)" or
                "System.Random.NextInt64()" or "System.Random.NextInt64(long)" or "System.Random.NextInt64(long, long)" or
                "System.Random.NextSingle()" or "System.Random.NextDouble()" or
                "System.Random.NextBytes(byte[])" or "System.Random.NextBytes(System.Span<byte>)",
            // Mirror ListOwnership.Mutates. Element types can contain nested generics and tuples.
            "external-mutation" => Matches("External collection mutation") && Operation.EndsWith(')') &&
                Regex.IsMatch(Operation, @"^System\.Collections\.Generic\.List<.+>\.(Add|AddRange|Insert|InsertRange|Clear|Remove|RemoveAt|RemoveRange|RemoveAll|Reverse|Sort|TrimExcess|EnsureCapacity)\(",
                    RegexOptions.NonBacktracking),
            "mutable-global-state" => Matches("Mutable global read") ||
                Matches("Mutable static or external declaration") && Member == Operation && !Operation.EndsWith(')'),
            _ => false
        };
    }

    public static Diagnostic Enrich(Diagnostic diagnostic)
    {
        if (diagnostic.Site is not { } site) return diagnostic;
        var advice = ForSite(site);
        return diagnostic with { Site = null, Guidance = advice?.ValidFor(diagnostic) == true ? advice : null };
    }

    private static Guidance? ForSite(FindingSite site) => site.Category switch
    {
        "clock-read" => ForClock(site),
        "id-generation" => new(site.Category, site.Member, site.Operation,
            "Roslyn resolved a call to a framework GUID generator.",
            "Replaying a command may assign a different ID, even with a fixed version 7 timestamp.",
            "Generate the ID in Shell and pass it into Core. Reuse the assigned ID on retries of the same command.",
            "static (Guid Id, int Count) Create(Guid id, int count) => (id, count);",
            "Replay a command twice with one fixed ID. Check both results retain it, then pass a different ID."),
        "randomness" => new(site.Category, site.Member, site.Operation,
            "Roslyn resolved a call to a System.Random sampling method.",
            "Results may depend on generator state and the order of calls.",
            "Draw in Shell and pass the sampled value into Core. Preserve the range and draw order.",
            "static bool Wins(int draw, int threshold) => draw < threshold;",
            "With a threshold of 5, repeat draws 4 and 5. Expect true and false respectively."),
        "external-mutation" => new(site.Category, site.Member, site.Operation,
            "The analyzer traced this mutating List<T> call to external storage.",
            "A caller may observe changed contents or capacity through another reference.",
            "Return a change from Core. Apply it in Shell after the decision, preserving order and retry semantics.",
            "static (int Position, int Item) PlanAppend(int count, int item) => (count, item);",
            "Plan an append twice for the same list length. Check identical results and unchanged input before applying once."),
        // A field can reference itself in its initializer, so the two display names may coincide.
        "mutable-static-declaration" or "mutable-global-state" => new("mutable-global-state", site.Member, site.Operation,
            site.Category == "mutable-static-declaration" ? "Roslyn identified a mutable static declaration." :
                "Roslyn resolved a reference to a mutable static field.",
            "One request may affect a later decision through shared state.",
            "Keep shared state in Shell. Pass a snapshot to Core and return proposed changes as values.",
            "static int Charge(int count, int rate) => count * rate;",
            "Charge two items at rates 3, 5 and 3. Expect 6, 10 and 6 regardless of call order."),
        "unresolved-call" => new(site.Category, site.Member, site.Operation,
            "Roslyn identified a dispatch target signature. The analyzer could not verify the runtime implementation.",
            "The selected implementation might read state or perform I/O. This finding alone proves neither.",
            "Inspect the actual target and captured state. For an effectful provider, resolve the value in Shell when needed and pass it to Core.",
            "static int Total(int quantity, int unitPrice) => quantity * unitPrice;",
            "Repeat the calculation with a fixed price. Verify Shell calls the provider only when a price is needed."),
        _ => null
    };

    private static Guidance? ForClock(FindingSite site)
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

    private static bool WithOffset(FindingSite site) =>
        site.Operation.StartsWith("System.DateTimeOffset.", StringComparison.Ordinal);

    private static string ExampleFor(FindingSite site, string parameter) => WithOffset(site)
        ? $"static (int Id, DateTimeOffset CreatedAt) Create(int id, DateTimeOffset {parameter}) => (id, {parameter});"
        : $"static bool IsDue(DateTime cutoff, DateTime {parameter}) => {parameter} >= cutoff;";

    private static string TestFor(FindingSite site) => WithOffset(site)
        ? "Pass a fixed instant twice. Verify the returned timestamp preserves both the instant and the supplied offset."
        : "Test one tick before, at and one tick after the cutoff. For this inclusive example expect false, true, true.";
}
