using Documents;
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
        "compared":{{c.Compared}},
        "samples":[
        {{string.Join(",\n", c.Samples.Select(s => JsonSerializer.Serialize(s, Options)))}}
        ]}
        """ + "\n";

    private static string Describe(Result r) => string.Join(";", r.Violations.Select(f => $"{f.Code}:{f.Subject}")
        .Concat(r.Reviews.Select(f => $"?{f.Code}:{f.Subject}")));

    public static Declaration Declared(Trial trial, Snapshot observed) => new([1, 2], trial.Writers, trial.Readers
        .Select(r => Clients.WithSaves(r, observed.Stored.Select(s => s.Shape).Concat(trial.Writers.Select(w => w.Shape)), trial.SavedVersion)).ToArray());

    public static void Run(Capture capture, bool write)
    {
        if (capture.Samples.Length != Cases.All.Length) throw new InvalidOperationException("Incomplete matrix");
        var rows = new StringBuilder();
        var totals = new Dictionary<Verdict, int>();
        foreach (var (trial, sample) in Cases.All.Zip(capture.Samples))
        {
            var result = Agreement.Check(Declared(trial, sample.Observed), sample.Observed);
            if (sample.Name != trial.Name || Describe(result) != trial.Expected || sample.Outcome != trial.Outcome)
                throw new InvalidOperationException($"{trial.Name}: got {Describe(result)} and {sample.Outcome}");
            totals[result.Verdict] = totals.GetValueOrDefault(result.Verdict) + 1;
            var codes = result.Violations.Concat(result.Reviews).Select(f => f.Code).Distinct().DefaultIfEmpty("—");
            rows.AppendLine($"| {totals.Values.Sum()} | {trial.Name} | {result.Verdict} | {string.Join(", ", codes)} | {sample.Outcome} |");
        }
        var controls = Controls.Verify(capture);
        var summary = $"Verified {capture.Samples.Length} deployments on MongoDB {capture.Server}. " +
            string.Join(", ", totals.OrderBy(t => t.Key).Select(t => $"{t.Key} {t.Value}")) + $". {controls.Length} controls. The live run judged {capture.Compared} documents the same as the server.";
        var report = $"""
            # POC-DB03 · MongoDB document and schema results

            [Experiment](../README.md) · [Clients](../Clients.cs) · [Evidence](evidence.json)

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
        else if (File.ReadAllText(path).ReplaceLineEndings("\n") != content)
            throw new InvalidDataException($"Evidence changed in {path}");
    }
}
