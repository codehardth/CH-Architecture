using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Architecture.Policy;

namespace ChArch;

internal sealed record TeamInput(string Repository, string Revision, string File);
internal sealed record TeamManifest(string Schema, TeamInput[] Reports, Benchmark[]? Accuracy = null);
internal sealed record SourceReport(string File, Report Report);
internal sealed record RepositoryResult(string Repository, string Revision, string Status, int Exit, SourceReport[] Reports)
{
    // Partial evidence from a failed check is visible, but never counted as a completed scan.
    public long? Findings => Sum(false);
    public long? Added => Sum(true);

    private long? Sum(bool gate)
    {
        long? total = null;
        foreach (var source in Reports)
        {
            var report = source.Report;
            if (report.Exit == 2 || (report.Gate != null) != gate) continue;
            total = (total ?? 0) + (report.Gate?.Total.Added ?? report.Diagnostics.Sum(d => (long)(d.Count ?? 1)));
        }
        return total;
    }
}

internal sealed record TeamResult(string Status, int Exit, RepositoryResult[] Repositories, Series[]? Accuracy = null)
{
    public string Schema => "ch.architecture.dashboard/1";
    public long? Findings => Repositories.Any(r => r.Findings != null) ? Repositories.Sum(r => r.Findings) : null;
    public long? Added => Repositories.Any(r => r.Added != null) ? Repositories.Sum(r => r.Added) : null;
    public int ReportCount => Repositories.Sum(r => r.Reports.Length);
}

internal static class Dashboard
{
    private const int MiB = 1024 * 1024;
    internal const int ReportLimit = 16 * MiB;
    private static readonly JsonSerializerOptions Input = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        RespectNullableAnnotations = true
    };
    private static readonly JsonSerializerOptions Required = new(Input) { RespectRequiredConstructorParameters = true };
    private static readonly JsonSerializerOptions Manifest = new(Required)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new ExactDecimalConverter() }
    };

    // The default decimal reader can silently round a nonzero RSS measurement to zero.
    private sealed class ExactDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var number = JsonElement.ParseValue(ref reader);
            if (number.ValueKind != JsonValueKind.Number || !number.TryGetDecimal(out var value) ||
                !JsonElement.DeepEquals(number, JsonSerializer.SerializeToElement(value)))
                throw new JsonException("Expected an exactly representable decimal measurement.");
            return value;
        }

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    public static int Run(string[] args)
    {
        var (input, format) = args switch
        {
            ["dashboard", "--input", var file] => (file, "html"),
            ["dashboard", "--input", var file, "--format", "html" or "json"] => (file, args[4]),
            ["dashboard", "--format", "html" or "json", "--input", var file] => (file, args[2]),
            _ => (null, "")
        };
        if (input == null)
        {
            Console.Error.WriteLine("Usage: ch-arch dashboard --input team.json [--format html|json]");
            return 2;
        }
        try
        {
            var budget = MiB;
            var path = Path.GetFullPath(input);
            using var document = JsonDocument.Parse(Read(path, ref budget), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.TryGetProperty("accuracy", out var groups) && groups.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Expected an accuracy array.");
            if (root.TryGetProperty("schema", out var schema) && schema.ValueEquals("ch.architecture.accuracy/1"))
            {
                var data = root.Deserialize<BenchmarkManifest>(Manifest)!;
                var accuracy = new AccuracyReport(Accuracy.Compare(data.Accuracy), Accuracy.Check(data.Pilot));
                var payload = JsonSerializer.Serialize(accuracy, Report.JsonOptions);
                if (format == "json") Console.WriteLine(payload);
                else AccuracyHtml.Write(Console.Out, accuracy, payload);
                return 0; // Rendered evidence. No architecture verdict.
            }
            var result = Load(path, root.Deserialize<TeamManifest>(Manifest));
            var json = JsonSerializer.Serialize(result, Report.JsonOptions);
            if (format == "json") Console.WriteLine(json);
            else DashboardHtml.Write(Console.Out, result, json);
            return result.Exit;
        }
        // Half of an escaped surrogate pair in a property name throws InvalidOperationException, not JsonException.
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException
            or JsonException or InvalidOperationException)
        {
            Console.Error.WriteLine("DASH001 · Cannot read dashboard manifest. " + ex.Message);
            return 2;
        }
    }

    internal static bool Label(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 256 && value.Trim() == value && !value.Any(char.IsControl);

    private static (string Status, int Exit) Combine(IEnumerable<int> exits)
    {
        static Decision FromExit(int code) => code switch
        {
            0 => new Pass(), 1 => new Block("dashboard", "block"), 3 => new Review("dashboard", "review"),
            _ => new CheckFailed("dashboard", "check-failed")
        };
        return Adapter.Describe(Engine.Combine([.. exits.Select(FromExit)]));
    }

    private static TeamResult Load(string path, TeamManifest? team)
    {
        if (team is not { Schema: "ch.architecture.team/1", Reports.Length: > 0 and <= 200 } ||
            team.Reports.Any(r => r == null || !Label(r.Repository) || !Label(r.Revision) || !Label(r.File)))
            throw new InvalidDataException("Expected ch.architecture.team/1 with 1 to 200 repository, revision and file entries.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var repositories = new List<RepositoryResult>();
        var accuracy = team.Accuracy == null ? null : Accuracy.Compare(team.Accuracy);
        var budget = 64 * MiB;
        foreach (var group in team.Reports.GroupBy(r => r.Repository, StringComparer.OrdinalIgnoreCase))
        {
            var revision = group.First().Revision;
            var reports = new List<SourceReport>();
            var scopes = new HashSet<(string?, string)>();
            foreach (var item in group)
            {
                if (item.Repository != group.Key || item.Revision != revision || !seen.Add(item.File))
                    throw new InvalidDataException("Use a consistent repository name, one revision per repository and distinct report files.");
                var report = Import(Path.GetDirectoryName(path)!, item, ref budget);
                if (report.Exit != 2 && !scopes.Add((report.Operation, report.Policy ?? Configuration.FileName)))
                    throw new InvalidDataException($"Duplicate operation and policy for {item.Repository}.");
                reports.Add(new(item.File, report));
            }
            var decision = Combine(reports.Select(r => r.Report.Exit));
            repositories.Add(new(group.Key, revision, decision.Status, decision.Exit, [.. reports]));
        }
        var overall = Combine(repositories.Select(r => r.Exit));
        return new(overall.Status, overall.Exit, [.. repositories], accuracy);
    }

    private static byte[] Read(string path, ref int remaining)
    {
        using var stream = File.OpenRead(path);
        var size = stream.Length;
        if (size <= 0 || size > Math.Min(ReportLimit, remaining)) throw new InvalidDataException("Empty file or input limit exceeded.");
        remaining -= (int)size;
        var data = new byte[size];
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1) throw new InvalidDataException("File changed while reading.");
        // Windows PowerShell 5.1 redirects to UTF-16, and some editors add a UTF-8 byte order mark.
        return data switch
        {
            [0xEF, 0xBB, 0xBF, .. var text] => text,
            [0xFF, 0xFE, .. var text] => Encoding.UTF8.GetBytes(new UnicodeEncoding(false, false, true).GetString(text)),
            [0xFE, 0xFF, .. var text] => Encoding.UTF8.GetBytes(new UnicodeEncoding(true, false, true).GetString(text)),
            _ => data
        };
    }

    private static Report Import(string root, TeamInput input, ref int budget)
    {
        static Report Missing(string reason) => Report.Failure(new("DASH002", "error", reason));
        try
        {
            if (!input.File.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || input.File.IndexOfAny(['\\', ':']) >= 0)
                return Missing("Use a relative JSON path with forward slashes.");
            var path = root;
            foreach (var part in input.File.Split('/'))
            {
                if (part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.'))
                    return Missing("The report must be inside the manifest directory.");
                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    return Missing("Linked report paths are unsupported.");
            }
            var bytes = Read(path, ref budget);
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var rootElement = doc.RootElement;
            if (rootElement.ValueKind != JsonValueKind.Object ||
                !rootElement.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String || !schema.ValueEquals("ch.architecture/1") ||
                !rootElement.TryGetProperty("exit", out _))
                return Missing("Expected a versioned ch.architecture/1 JSON report with an exit code.");
            // Older adapters used "clock" for internal metadata. Never import it as public data.
            if (rootElement.TryGetProperty("diagnostics", out var diagnostics) &&
                diagnostics.EnumerateArray().Any(d => d.TryGetProperty("clock", out var clock) && clock.ValueKind != JsonValueKind.Null))
                return Missing("Internal adapter metadata in report.");
            // Reject missing gate counters rather than letting absent integers default to zero.
            if (rootElement.TryGetProperty("gate", out var gate)) gate.Deserialize<GateResult>(Required);
            var report = rootElement.Deserialize<Report>(Input);
            if (report?.Gate is { } result && Commit(result.Head) && result.Head != input.Revision)
                return Missing($"The gate scanned {result.Head}. Use this full SHA as the revision, or supply the report of the listed revision.");
            if (report == null || !Consistent(report, input.Revision))
                return Missing("Inconsistent check or gate report. Verify status, coverage, diagnostics and gate revision.");
            return report;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Missing("Report missing, unreadable or outside the file size limits.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return Missing("Invalid JSON report or incompatible fields."); }
    }

    private static bool Commit(string id) => id.Length is 40 or 64 && id.All(char.IsAsciiHexDigit);

    private static bool Consistent(Report r, string revision)
    {
        if ((r.Status, r.Exit) is not (("pass", 0) or ("block", 1) or ("check-failed", 2) or ("review", 3)) ||
            r.Operation is not (null or "gate") || (r.Policy != null && !Label(r.Policy)) ||
            r.Covered == null || !r.Covered.All(Label) || r.Diagnostics == null ||
            (r.Exit == 0) != (r.Diagnostics.Length == 0) ||
            r.Diagnostics.Any(d => d == null || !Label(d.Id) || string.IsNullOrWhiteSpace(d.Message) ||
                d.Site != null || d.Guidance?.ValidFor(d) == false ||
                d.Severity is not ("error" or "warning") || d.Count <= 0 || d.Line < 0 || d.Column < 0 ||
                r.Exit == 3 && d.Severity == "error") ||
            r.Exceptions?.Any(e => e == null || e.Key == null || !Label(e.Key.Rule) ||
                e.Status is not ("applied" or "unused") || string.IsNullOrWhiteSpace(e.Reason)) == true) return false;
        if (r.Exit == 2) return r.Covered.Length == 0 && r.Gate == null;
        if (Label(r.Project) == Label(r.Solution)) return false;
        if (r.Project != null ? !Compiler.Required.All(r.Covered.Contains)
                              : !r.Covered.Contains("AR002") || !r.Covered.Contains("AR004")) return false;
        if (r.Summary is { } summary)
        {
            var grouped = r.Diagnostics.Where(d => d.Count != null).ToArray();
            if (grouped.Length != summary.Entries || grouped.Sum(d => (long)d.Count!) != summary.Findings) return false;
        }
        if (r.Operation == null) return r.Gate == null;
        // Control reviews are separate from the code comparison.
        var gate = r.Gate;
        return gate is { Total: { Added: >= 0, Existing: >= 0, Resolved: >= 0 }, Moved: >= 0 } &&
            gate.Head == revision && Commit(revision) && Commit(gate.Base) && Commit(gate.RequestedBase) &&
            gate.BaseStatus is "pass" or "block" or "review" && gate.HeadStatus is "pass" or "block" or "review" &&
            r.Diagnostics.Where(d => d.Id is "GATE004" or "GATE005").All(d => d.Severity == "warning" && GitSnapshot.ValidPath(d.File)) &&
            gate.Total.Added == r.Diagnostics.Count(d => d.Id is not ("GATE003" or "GATE004" or "GATE005")) &&
            r.Diagnostics.Count(d => d.Id == "GATE003") == (gate.PolicyChanged ? 1 : 0);
    }
}
