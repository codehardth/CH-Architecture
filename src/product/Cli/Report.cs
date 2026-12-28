using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChArch;

internal sealed record Generated(string Generator, int Findings, int Forbidden, bool Accepted);
internal sealed record Purity(string Profile, int ScanBuildExit);
// Present only when a full list would not fit. Findings is the real number, Entries the number listed.
internal sealed record Summary(int Findings, int Entries);
internal sealed record ProjectEdges(string Project, string[] References);
internal sealed record Report(string Status, int Exit, string? Project, string[] Covered, Diagnostic[] Diagnostics,
    Generated[]? Generated = null, Purity? Purity = null, Summary? Summary = null, string? Policy = null, string? Operation = null,
    string? Solution = null, ProjectEdges[]? Projects = null, GateResult? Gate = null, ExceptionEvidence[]? Exceptions = null)
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string Schema => "ch.architecture/1";
    public static Report Failure(Diagnostic issue, string? project = null) =>
        new("check-failed", 2, project, [], [issue]);

    private object Sarif() => new
    {
        version = "2.1.0",
        runs = new[]
        {
            new
            {
                tool = new { driver = new { name = "CH.Architecture", semanticVersion = Configuration.Version } },
                properties = new { operation = Operation, status = Status, project = Project, solution = Solution, projects = Projects, policy = Policy, covered = Covered, generated = Generated, purity = Purity, summary = Summary, gate = Gate, exceptions = Exceptions },
                invocations = new[] { new { executionSuccessful = Exit != 2, exitCode = Exit } },
                results = Diagnostics.Select(d => new
                {
                    ruleId = d.Id,
                    level = d.Severity,
                    message = new { text = d.Message },
                    occurrenceCount = d.Count,
                    properties = d.Guidance == null ? null : new { guidance = d.Guidance },
                    locations = d.File == null ? null : new[]
                    {
                        new
                        {
                            physicalLocation = new
                            {
                                artifactLocation = new { uri = string.Join("/", d.File.Split('/').Select(Uri.EscapeDataString)) },
                                region = d.Line <= 0 ? null : new { startLine = d.Line, startColumn = Math.Max(1, d.Column) }
                            }
                        }
                    }
                })
            }
        }
    };

    public void Print(string format)
    {
        // Expand only findings left after grouping, exceptions and gate comparison.
        // All formats use the same selection. Advice must not push a previously
        // importable JSON report over the dashboard limit.
        var report = this with { Diagnostics = [.. Diagnostics.Select(d => Guidance.Enrich(d with { Anchor = null }))] };
        string? json = null;
        if (report.Diagnostics.Any(d => d.Guidance != null))
        {
            json = JsonSerializer.Serialize(report, JsonOptions);
            if (System.Text.Encoding.UTF8.GetByteCount(json) + Environment.NewLine.Length > Dashboard.ReportLimit)
            {
                report = report with { Diagnostics = [.. report.Diagnostics.Select(d => d with { Guidance = null })] };
                json = null;
            }
        }
        report.Write(format, json);
    }

    private void Write(string format, string? json)
    {
        if (format != "text")
        {
            // Keep the default HTML-safe JSON encoder. HTML embeds this same public payload.
            if (format == "sarif") json = JsonSerializer.Serialize(Sarif(), JsonOptions);
            json ??= JsonSerializer.Serialize(this, JsonOptions);
            if (format == "html") HtmlReport.Write(Console.Out, this, json);
            else Console.WriteLine(json);
            return;
        }
        if (Gate is { } gate)
        {
            Console.WriteLine($"base {gate.Base} ({gate.BaseStatus}) · head {gate.Head} ({gate.HeadStatus})");
            if (gate.Base != gate.RequestedBase) Console.WriteLine($"base is the merge base of head and {gate.RequestedBase}");
            Console.WriteLine($"{gate.Total.Existing} existing · {gate.Total.Added} added · {gate.Total.Resolved} resolved · {gate.Moved} moved");
        }
        if (Operation == "validate") Console.WriteLine("validate · configuration only · no build or rule checks");
        if (Policy != null) Console.WriteLine($"policy · {Policy}");
        if (Projects != null) Console.WriteLine($"solution · {Projects.Length} projects · {Projects.Sum(p => p.References.Length)} direct references");
        if (Purity != null) Console.WriteLine($"{Purity.Profile} · scan build exit {Purity.ScanBuildExit} · dotnet build reports findings as information");
        foreach (var e in Exceptions ?? []) Console.WriteLine($"exception · {e}");
        foreach (var d in Diagnostics)
        {
            var location = d.File == null ? "" : d.Line <= 0 ? $"{d.File}: " : $"{d.File}({d.Line},{d.Column}): ";
            Console.WriteLine($"{location}{d.Severity} {d.Id}: {d.Message}{(d.Count > 1 ? $" (first of {d.Count} in this file)" : "")}");
            if (d.Guidance is { } guide)
            {
                Console.WriteLine($"  {guide.Category} · {guide.Member} · {guide.Operation}");
                Console.WriteLine($"  Evidence · {guide.Evidence}");
                Console.WriteLine($"  Possible impact · {guide.PossibleImpact}");
                Console.WriteLine($"  Suggested fix · {guide.SuggestedFix}");
                Console.WriteLine($"  Example · {guide.Example}");
                Console.WriteLine($"  Suggested test · {guide.SuggestedTest}");
            }
        }
        foreach (var g in Generated ?? [])
            if (g.Accepted) Console.WriteLine($"accepted FC012G: {g.Generator}, {g.Findings} findings, {g.Forbidden} forbidden operations");
        if (Summary != null)
            Console.WriteLine($"summarized · {Summary.Findings} findings in {Summary.Entries} entries, one per file and rule");
        Console.WriteLine($"{Status} · {Project ?? Solution ?? "ch-arch"} · {Diagnostics.Length} diagnostic(s)");
    }
}
