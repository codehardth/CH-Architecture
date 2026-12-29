using KeySpace;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class Study
{
    private const string Evidence = "results/evidence.json";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)!;
    public static Capture Replay() => Read<Capture>(Evidence);

    // One line per case keeps a changed observation visible in a diff.
    private static string Write(Capture c) => $$"""
        {"server":{{JsonSerializer.Serialize(c.Server)}},
        "categories":{{JsonSerializer.Serialize(c.Categories, Options)}},
        "samples":[
        {{string.Join(",\n", c.Samples.Select(s => JsonSerializer.Serialize(s, Options)))}}
        ]}
        """ + "\n";

    private static string Describe(Result r) => string.Join(";", r.Violations.Select(f => $"{f.Code}:{f.Subject}")
        .Concat(r.Reviews.Select(f => $"?{f.Code}:{f.Subject}")));

    public static void Run(Capture capture, bool write)
    {
        var reference = Read<Declaration>("fixtures/declared.json");
        if (capture.Samples.Length != Cases.All.Length) throw new InvalidOperationException("Incomplete matrix");
        var rows = new StringBuilder();
        var totals = new Dictionary<Verdict, int>();
        foreach (var (trial, sample) in Cases.All.Zip(capture.Samples))
        {
            var declared = trial.Declare?.Invoke(reference) ?? reference;
            var result = Ownership.Check(declared, sample.Observed with { Categories = capture.Categories });
            if (sample.Name != trial.Name || Describe(result) != trial.Expected || sample.Outcome != trial.Outcome)
                throw new InvalidOperationException($"{trial.Name}: got {Describe(result)} and {sample.Outcome}");
            totals[result.Verdict] = totals.GetValueOrDefault(result.Verdict) + 1;
            var codes = result.Violations.Concat(result.Reviews).Select(f => f.Code).Distinct().DefaultIfEmpty("—");
            rows.AppendLine($"| {totals.Values.Sum()} | {trial.Name} | {result.Verdict} | {string.Join(", ", codes)} | {sample.Outcome} |");
        }
        var controls = Controls.Verify(reference, capture);
        var summary = $"Verified {capture.Samples.Length} deployments on Redis {capture.Server}. " +
            string.Join(", ", totals.OrderBy(t => t.Key).Select(t => $"{t.Key} {t.Value}")) + $". {controls.Length} controls.";
        var report = $"""
            # POC-DB04 · Redis key ownership results

            [Experiment](../README.md) · [Declaration](../fixtures/declared.json) · [Evidence](evidence.json)

            {summary}

            The last column is what a client saw after the snapshot, not a prediction. Each case expects exact findings and one exact outcome.

            | # | Deployment | Verdict | Findings | Observed with a real client |
            |---|---|---|---|---|
            {rows.ToString().TrimEnd()}

            ## Checker controls

            {string.Join("\n", controls.Select(c => "- " + c))}

            """;
        Compare(Evidence, Write(capture), write);
        Compare("results/outcomes.md", report, write);
        Console.WriteLine(summary);
    }

    private static void Compare(string path, string actual, bool write)
    {
        var content = actual.ReplaceLineEndings("\n");
        if (write) File.WriteAllText(path, content);
        else
        {
            var saved = File.ReadAllText(path).ReplaceLineEndings("\n");
            if (saved == content) return;
            var at = saved.Zip(content).TakeWhile(p => p.First == p.Second).Count();
            throw new InvalidDataException($"Evidence changed in {path} near {content[Math.Max(0, at - 80)..Math.Min(content.Length, at + 80)]}");
        }
    }
}
