using Resolution;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

const int Random = 4000;
static string Compact<T>(T value) => JsonSerializer.Serialize(value, Wire.Options);
static string Opa() => Environment.GetEnvironmentVariable("OPA") ?? "opa";

static string Start(string input, params string[] arguments)
{
    using var process = Process.Start(new ProcessStartInfo(Opa(), arguments)
        { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
    var error = process.StandardError.ReadToEndAsync();
    var output = process.StandardOutput.ReadToEndAsync();
    process.StandardInput.Write(input);
    process.StandardInput.Close();
    process.WaitForExit();
    return process.ExitCode == 0 ? output.Result : throw new InvalidOperationException(output.Result + error.Result);
}

if (args is ["--corpus", var folder])
{
    // Inputs and C# answers for faults.py, which changes one engine at a time.
    var cases = Corpus.Recorded().Concat(Corpus.Generated(Random)).ToArray();
    File.WriteAllText(Path.Combine(folder, "requests.json"), Compact(cases.Select(Corpus.ToRequest)));
    File.WriteAllText(Path.Combine(folder, "answers.json"), Compact(cases.Select(c => Resolver.Run(c.Input, c.Policy, c.Today))));
    // The same contract in the form that opa check can read.
    File.WriteAllText(Path.Combine(folder, "input.schema.json"),
        System.Text.Json.Schema.JsonSchemaExporter.GetJsonSchemaAsNode(Wire.Options, typeof(Request)).ToJsonString());
    return 0;
}
if (args is ["--check"] or ["--write"])
{
    var recorded = Corpus.Recorded().ToArray();
    var cases = recorded.Concat(Corpus.Generated(Random)).ToArray();
    var watch = Stopwatch.StartNew();
    // Evaluate every case in one process. The query replaces the input document for each case.
    var requests = Compact(cases.Select(Corpus.ToRequest));
    using var answer = JsonDocument.Parse(Start(requests, "eval", "--strict-builtin-errors", "--format", "json", "--stdin-input",
        "--data", "resolution.rego", "[r | some c in input; r := data.ch.resolution.report with input as c]"));
    var results = answer.RootElement.GetProperty("result")[0].GetProperty("expressions")[0].GetProperty("value").EnumerateArray().ToArray();
    if (results.Length != cases.Length) throw new InvalidOperationException($"OPA answered {results.Length} of {cases.Length} cases");
    var levels = new Dictionary<Level, int>();
    var codes = new SortedDictionary<string, int>(StringComparer.Ordinal);
    foreach (var (item, result) in cases.Zip(results))
    {
        var expected = Resolver.Run(item.Input, item.Policy, item.Today);
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected, Wire.Options), result))
            throw new InvalidOperationException($"{item.Name}\nInput {Compact(Corpus.ToRequest(item))}\nC# {Compact(expected)}\nOPA {result}");
        levels[expected.Level] = levels.GetValueOrDefault(expected.Level) + 1;
        foreach (var d in expected.Decisions) codes[d.Result.Code] = codes.GetValueOrDefault(d.Result.Code) + 1;
    }
    var report = new StringBuilder();
    report.AppendLine("# POC-DISC09 · Agreement between OPA and the CH resolver");
    report.AppendLine();
    report.AppendLine("[Experiment](../README.md) · [Faults](faults.md) · [Timing](benchmark.md)");
    report.AppendLine();
    report.AppendLine($"Both engines returned the same complete report on all {cases.Length} cases. {recorded.Length} replay DISC06 observations and {Random} are generated with a fixed seed. A report includes every decision, matching rule, exception status and issue.");
    report.AppendLine();
    report.AppendLine("| Overall level | Cases |");
    report.AppendLine("|---|---:|");
    foreach (var (level, count) in levels.OrderBy(l => l.Key)) report.AppendLine($"| {level} | {count} |");
    report.AppendLine();
    report.AppendLine("| Decision code | Decisions |");
    report.AppendLine("|---|---:|");
    foreach (var (code, count) in codes) report.AppendLine($"| {code} | {count} |");
    if (args[0] == "--write") File.WriteAllText("results/agreement.md", report.ToString().ReplaceLineEndings("\n"));
    else if (File.ReadAllText("results/agreement.md").ReplaceLineEndings("\n") != report.ToString().ReplaceLineEndings("\n"))
        throw new InvalidDataException("Results changed");
    Console.WriteLine($"Same report on {cases.Length} cases in {watch.Elapsed.TotalSeconds:F1} s");
    return 0;
}
if (args is ["--bench"])
{
    await Benchmark.Run(Opa());
    return 0;
}
Console.Error.WriteLine("Use --check, --write, --bench or --corpus FOLDER");
return 2;
