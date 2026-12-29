using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Architecture.Policy;

namespace ChArch;

internal sealed class Baseline
{
    private const string Schema = "ch.architecture.baseline/1";
    private const int MaxBytes = 64 * 1024 * 1024;
    internal sealed record Identity(string Rule, string Severity, string File, string Subject, string? Detail);
    private sealed record Entry(Identity Key, int Count);
    private sealed record Document(string Schema, string Policy, string? Project, string? Solution, string[] Covered, Entry[] Findings);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
        // The file is reviewed in pull requests: same bytes on every OS, Thai paths and generic members as they are.
        NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    // Length-unambiguous encoding. Keep source fragments out of the checked-in snapshot.
    internal static string Digest(params string[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));

    private readonly string path;
    private readonly string action;
    private readonly byte[]? original;
    private readonly Document? previous;

    private Baseline(string path, string action, byte[]? original, Document? previous) =>
        (this.path, this.action, this.original, this.previous) = (path, action, original, previous);

    private static Problem Invalid(string reason) => new("CLI004", reason);

    private static void CheckPath(string path, bool create)
    {
        var parts = path.Split('/');
        if (!path.EndsWith(".json", StringComparison.Ordinal) || Path.IsPathRooted(path) ||
            path.Any(c => char.IsControl(c) || c is ':' or '\\') ||
            parts.Any(p => p is "" or "." or ".." || p.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw Invalid("Use a repository-relative baseline .json path with forward slashes.");
        var current = ".";
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            if (new FileInfo(current).LinkTarget != null)
                throw Invalid("Symlinks are unsupported in baseline paths.");
        }
        if (!Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(path)))) throw Invalid("Missing baseline directory.");
        var file = new FileInfo(path);
        if (create)
        {
            if (file.Exists || Directory.Exists(path)) throw Invalid($"Refusing to replace {path}. Use baseline diff and update, or delete the file to start over.");
        }
        else if (!file.Exists || file.Length > MaxBytes) throw Invalid($"Expected an existing baseline up to 64 MiB at {path}.");
    }

    public static Baseline Open(string path, string action)
    {
        CheckPath(path, action == "create");
        if (action == "create") return new(path, action, null, null);
        var bytes = File.ReadAllBytes(path);
        try
        {
            var doc = JsonSerializer.Deserialize<Document>(bytes, Options);
            if (doc?.Schema != Schema) throw Invalid($"Expected {Schema} in {path}.");
            var seen = new HashSet<Identity>();
            long total = 0;
            foreach (var entry in doc.Findings)
            {
                if (entry is not { Count: > 0, Key: { } key } || !seen.Add(key) ||
                    (total += entry.Count) > int.MaxValue || !Valid(key, doc.Covered))
                    throw Invalid($"Invalid or duplicate finding in {path}.");
            }
            return new(path, action, bytes, doc);
        }
        catch (JsonException) { throw Invalid($"Malformed baseline in {path}."); }
    }

    private static bool Valid(Identity key, string[] covered)
    {
        if (string.IsNullOrWhiteSpace(key.File) || string.IsNullOrWhiteSpace(key.Subject) ||
            Path.IsPathRooted(key.File) || key.File.Split('/').Contains("..")) return false;
        if (key.Rule is "AR002" or "AR004") return covered.Contains(key.Rule) && key.Severity == "error" && key.Detail == null;
        if (key.Detail is not { Length: 64 } || !key.Detail.All(char.IsAsciiHexDigitLower)) return false;
        return key.Rule switch
        {
            "FC012" => covered.Contains(key.Rule) && key.Severity == "error",
            "FC012U" => covered.Contains(key.Rule) && key.Severity is "warning" or "error",
            "FC012M" or "FC012G" or "SPEC007" => covered.Contains("FC012") && key.Severity == "warning",
            _ => false
        };
    }

    private static Identity Identify(Diagnostic d, string[] covered)
    {
        if (d is not { File: { } shown, Anchor: { } anchor, Count: null })
            throw Invalid("Missing individual finding evidence.");
        var file = anchor.File ?? shown;
        if (Path.IsPathRooted(file) || file.Split('/').Contains(".."))
            throw Invalid($"Cannot baseline {d.Id} in {file}. The file is outside the repository root, so its path is not stable. " +
                "Run from a root that contains it, or move the file into the repository.");
        var key = new Identity(d.Id, d.Severity, file, anchor.Subject, anchor.Detail);
        if (!Valid(key, covered)) throw Invalid($"Unsupported identity for {d.Id} in {file}.");
        return key;
    }

    private static ILookup<Identity, Diagnostic> Group(Report report)
    {
        if (report.Summary != null) throw Invalid($"Too many findings to baseline one by one ({report.Summary.Findings}). Fix some of them first.");
        return report.Diagnostics.ToLookup(d => Identify(d, report.Covered));
    }

    private static (Identity[] Keys, Occurrences[] Counts, Comparison Comparison) Compare(
        Dictionary<Identity, int> before, Dictionary<Identity, int> after, bool acceptNew)
    {
        var keys = before.Keys.Union(after.Keys).OrderBy(k => k.File, StringComparer.Ordinal)
            .ThenBy(k => k.Rule, StringComparer.Ordinal).ThenBy(k => k.Subject, StringComparer.Ordinal)
            .ThenBy(k => k.Severity, StringComparer.Ordinal).ThenBy(k => k.Detail, StringComparer.Ordinal).ToArray();
        var counts = keys.Select(k => new Occurrences(before.GetValueOrDefault(k), after.GetValueOrDefault(k))).ToArray();
        return (keys, counts, Engine.CompareBaseline([.. counts], acceptNew));
    }

    // Use exactly the same keys and multiplicities as a baseline diff, with fresh evidence on both sides.
    // Then pair what is left when a refactor changed only the file or only the member around the same operation.
    internal static (Difference Total, int Moved, Diagnostic[] Added) Additions(Report previous, Report current)
    {
        var (before, after) = (Group(previous), Group(current));
        var (keys, _, comparison) = Compare(before.ToDictionary(g => g.Key, g => g.Count()),
            after.ToDictionary(g => g.Key, g => g.Count()), false);
        Diagnostic[] added = [.. keys.SelectMany(k => after[k].Skip(before[k].Count()))];
        Diagnostic[] resolved = [.. keys.SelectMany(k => before[k].Skip(after[k].Count()))];
        var moved = 0;
        void Pair(Func<Diagnostic, string> place)
        {
            (string, string, string, string) Key(Diagnostic d) => (d.Id, d.Severity, d.Anchor!.Operation!, place(d));
            var old = resolved.Where(d => d.Anchor!.Operation != null).ToLookup(Key);
            var now = added.Where(d => d.Anchor!.Operation != null).ToLookup(Key);
            var gone = old.SelectMany(g => g.Take(now[g.Key].Count())).ToHashSet(ReferenceEqualityComparer.Instance);
            var kept = now.SelectMany(g => g.Take(old[g.Key].Count())).ToHashSet(ReferenceEqualityComparer.Instance);
            moved += kept.Count;
            resolved = [.. resolved.Where(d => !gone.Contains(d))];
            added = [.. added.Where(d => !kept.Contains(d))];
        }
        Pair(d => d.Anchor!.Subject);
        Pair(d => d.File!);
        return (new(comparison.Total.Existing, added.Length, resolved.Length), moved, added);
    }

    private sealed record Analysis(string[] Covered, ILookup<Identity, Diagnostic> Groups,
        Identity[] Keys, Occurrences[] Counts, Comparison Comparison)
    {
        public Document Snapshot(string policy, Report report) =>
            new(Schema, policy, report.Project, report.Solution, Covered,
                [.. Keys.Where(Groups.Contains).Select(k => new Entry(k, Groups[k].Count()))]);
    }

    private Analysis Analyze(Report report, string policy, bool acceptNew)
    {
        var covered = report.Covered.Order(StringComparer.Ordinal).ToArray();
        if (previous != null)
        {
            Problem Mismatch(string what, string? was, string? now) =>
                Invalid($"{path} was created for {what} {was ?? "none"}, and this scan uses {now ?? "none"}. " +
                    "Select another file with --baseline, or delete this one and run baseline create after reviewing the full check.");
            if (previous.Policy != policy) throw Mismatch("policy", previous.Policy, policy);
            if (previous.Project != report.Project) throw Mismatch("project", previous.Project, report.Project);
            if (previous.Solution != report.Solution) throw Mismatch("solution", previous.Solution, report.Solution);
            if (!previous.Covered.SequenceEqual(covered))
                throw Mismatch("rule set", JsonSerializer.Serialize(previous.Covered), string.Join(", ", covered));
        }
        var before = previous?.Findings.ToDictionary(e => e.Key, e => e.Count) ?? [];
        var groups = Group(report);
        var after = groups.ToDictionary(g => g.Key, g => g.Count());
        var (keys, counts, comparison) = Compare(before, after, acceptNew || action == "create");
        return new(covered, groups, keys, counts, comparison);
    }

    // Initial observations are pending review, not findings added since a known baseline.
    internal sealed record ReviewRow(Identity Key, int Pending, int Existing, int Added, int Resolved,
        string? File, int? Line, string? Message, CategoryCount[] Categories, Guidance? Guidance);
    // Identical text can reach different targets, for example a write that also appears in a lambda.
    internal sealed record CategoryCount(string Category, int Count);
    internal sealed record Preview(string Path, string Mode, int Pending, Difference Total,
        ReviewRow[] Changes, string? Approval, bool Written);

    internal Preview CreateVerified(string policy, Report observed, Report verified, Preview preview)
    {
        if (previous != null || preview.Approval == null) throw Invalid("Expected a first baseline preview.");
        byte[] Snapshot(Report report) => Encode(Analyze(report, policy, false).Snapshot(policy, report));
        var bytes = Snapshot(observed);
        if (observed.Exit != verified.Exit || !bytes.SequenceEqual(Snapshot(verified)))
            throw Invalid("Adoption and baseline scans disagree. Review the build configuration.");
        Save(bytes);
        return new(path, "created", 0, new(observed.Diagnostics.Length, 0, 0),
            [.. preview.Changes.Select(c => c with { Existing = c.Pending, Pending = 0 })], null, true);
    }

    internal Preview Review(Report report, string policy, string? context)
    {
        var analysis = Analyze(report, policy, false);
        var initial = previous == null;
        var changes = analysis.Keys.Select((key, i) =>
        {
            var delta = Engine.Compare(analysis.Counts[i]);
            var first = analysis.Groups[key].FirstOrDefault();
            return new ReviewRow(key, initial ? delta.Added : 0, delta.Existing, initial ? 0 : delta.Added,
                delta.Resolved, first?.File, first?.Line, first?.Message,
                [.. analysis.Groups[key].CountBy(d => d.Category).Select(c => new CategoryCount(c.Key, c.Value))
                    .OrderBy(c => c.Category, StringComparer.Ordinal)],
                first == null ? null : Guidance.Enrich(first).Guidance);
        }).ToArray();
        CheckPath(path, initial);
        if (original != null && !original.SequenceEqual(File.ReadAllBytes(path)))
            throw Invalid("Baseline changed during scan.");
        string? approval = null;
        if (initial && context != null)
        {
            var bytes = Encode(analysis.Snapshot(policy, report));
            approval = Digest("adopt/1", path, context, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        return new(path, initial ? "initial" : "compare", initial ? report.Diagnostics.Length : 0,
            initial ? new(0, 0, 0) : analysis.Comparison.Total, changes, approval, false);
    }

    public int PrintDiff(Report report, string policy, AgentReport output)
    {
        var (_, groups, keys, counts, comparison) = Analyze(report, policy, false);
        if (action != "diff" || original == null || !original.SequenceEqual(File.ReadAllBytes(path)))
            throw Invalid("Expected an unchanged baseline for diff.");
        Diagnostic[] added = [.. keys.SelectMany((key, i) => groups[key].Skip(counts[i].Previous))];
        var exit = comparison.MayUpdate ? 0 : 1;
        output.Print(report with { Exit = exit, Status = exit == 0 ? "pass" : "additions", Diagnostics = added },
            comparison.Total);
        return exit;
    }

    public int Finish(Report report, string policy, bool acceptNew, string format)
    {
        var analysis = Analyze(report, policy, acceptNew);
        var (_, groups, keys, counts, comparison) = analysis;
        var changes = keys.Select((key, i) =>
        {
            var delta = Engine.Compare(counts[i]);
            // Help the reviewer locate additions without persisting messages or positions in the snapshot.
            var sample = delta.Added == 0 ? null : groups[key].First();
            return new { key, delta, example = sample?.Message, file = sample?.File, line = sample?.Line };
        }).ToArray();
        var written = false;
        if (action != "diff" && comparison.MayUpdate)
            written = Save(Encode(analysis.Snapshot(policy, report)));
        var exit = comparison.MayUpdate ? 0 : 1;
        var total = comparison.Total;
        if (format == "json")
        {
            // Keep v1 null fields and stream the changes through the original JSON serializer.
            var result = new Dictionary<string, object>
            {
                ["schema"] = "ch.architecture.baseline.result/1", ["action"] = action, ["path"] = path,
                ["policy"] = policy, ["scanStatus"] = report.Status, ["exit"] = exit,
                ["written"] = written, ["total"] = total, ["changes"] = changes
            };
            if (report.Exceptions is { } evidence)
                result["exceptions"] = JsonSerializer.SerializeToElement(evidence, Report.JsonOptions);
            Console.WriteLine(JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
        }
        else
        {
            foreach (var e in report.Exceptions ?? []) Console.WriteLine($"exception · {e}");
            foreach (var c in changes.Where(c => c.delta.Added + c.delta.Resolved > 0))
            {
                var location = c.line is > 0 ? $"{c.file}({c.line})" : c.key.File;
                Console.WriteLine($"{location} · {c.key.Rule} {c.key.Subject} · +{c.delta.Added} -{c.delta.Resolved}");
                if (c.example != null) Console.WriteLine($"  {c.example}");
            }
            Console.WriteLine($"{action} · {path} · scan {report.Status} · {total.Existing} existing · {total.Added} added · {total.Resolved} resolved · {(written ? "written" : "unchanged")}");
            if (action == "update" && exit == 1) Console.WriteLine("Review additions before using update --accept-new.");
        }
        return exit;
    }

    private static byte[] Encode(Document document)
    {
        byte[] bytes = [.. JsonSerializer.SerializeToUtf8Bytes(document, Options), (byte)'\n'];
        if (bytes.Length > MaxBytes) throw Invalid("Baseline exceeds 64 MiB.");
        return bytes;
    }

    private bool Save(byte[] bytes)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        CheckPath(path, original == null);
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream) stream.Write(bytes);
            CheckPath(path, original == null);
            if (original != null && !original.SequenceEqual(File.ReadAllBytes(path)))
                throw Invalid("Baseline changed during scan.");
            // Git may check the file out with CRLF. JSON strings never contain a raw CR.
            if (original != null && original.Where(b => b != (byte)'\r').SequenceEqual(bytes)) return false;
            File.Move(temp, path, overwrite: original != null);
            return true;
        }
        finally { File.Delete(temp); }
    }
}
