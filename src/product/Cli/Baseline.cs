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
    private sealed record Identity(string Rule, string Severity, string File, string Subject, string? Detail);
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
        if (d is not { File: { } file, Anchor: { } anchor, Count: null })
            throw Invalid("Missing individual finding evidence.");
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
    internal static (Difference Total, Diagnostic[] Added) Additions(Report previous, Report current)
    {
        var before = Group(previous).ToDictionary(g => g.Key, g => g.Count());
        var groups = Group(current);
        var after = groups.ToDictionary(g => g.Key, g => g.Count());
        var (keys, _, comparison) = Compare(before, after, false);
        return (comparison.Total, [.. keys.SelectMany(k => groups[k].Skip(before.GetValueOrDefault(k)))]);
    }

    public int Finish(Report report, string policy, bool acceptNew, string format)
    {
        var covered = report.Covered.Order(StringComparer.Ordinal).ToArray();
        if (previous != null)
        {
            void Same(string what, string? was, string? now)
            {
                if (was != now)
                    throw Invalid($"{path} was created for {what} {was ?? "none"}, and this scan uses {now ?? "none"}. " +
                        "Select another file with --baseline, or delete this one and run baseline create after reviewing the full check.");
            }
            Same("policy", previous.Policy, policy);
            Same("project", previous.Project, report.Project);
            Same("solution", previous.Solution, report.Solution);
            Same("rules", string.Join(", ", previous.Covered), string.Join(", ", covered));
        }
        var before = previous?.Findings.ToDictionary(e => e.Key, e => e.Count) ?? [];
        var groups = Group(report);
        var after = groups.ToDictionary(g => g.Key, g => g.Count());
        var (keys, counts, comparison) = Compare(before, after, acceptNew || action == "create");
        var changes = keys.Select((key, i) =>
        {
            var delta = Engine.Compare(counts[i]);
            // Help the reviewer locate additions without persisting messages or positions in the snapshot.
            var sample = delta.Added == 0 ? null : groups[key].First();
            return new { key, delta, example = sample?.Message, line = sample?.Line };
        }).ToArray();
        var written = false;
        if (action != "diff" && comparison.MayUpdate)
        {
            var entries = keys.Where(after.ContainsKey).Select(k => new Entry(k, after[k])).ToArray();
            written = Save(new(Schema, policy, report.Project, report.Solution, covered, entries));
        }
        var exit = comparison.MayUpdate ? 0 : 1;
        var total = comparison.Total;
        if (format == "json")
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schema = "ch.architecture.baseline.result/1", action, path, policy, scanStatus = report.Status,
                exit, written, total, changes
            }, JsonSerializerOptions.Web));
        else
        {
            foreach (var c in changes.Where(c => c.delta.Added + c.delta.Resolved > 0))
            {
                var location = c.line is > 0 ? $"{c.key.File}({c.line})" : c.key.File;
                Console.WriteLine($"{location} · {c.key.Rule} {c.key.Subject} · +{c.delta.Added} -{c.delta.Resolved}");
                if (c.example != null) Console.WriteLine($"  {c.example}");
            }
            Console.WriteLine($"{action} · {path} · scan {report.Status} · {total.Existing} existing · {total.Added} added · {total.Resolved} resolved · {(written ? "written" : "unchanged")}");
            if (action == "update" && exit == 1) Console.WriteLine("Review additions before using update --accept-new.");
        }
        return exit;
    }

    private bool Save(Document document)
    {
        byte[] bytes = [.. JsonSerializer.SerializeToUtf8Bytes(document, Options), (byte)'\n'];
        if (bytes.Length > MaxBytes) throw Invalid("Baseline exceeds 64 MiB.");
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
