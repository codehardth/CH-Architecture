using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Architecture.Policy;

namespace ChArch;

internal sealed class Baseline
{
    private const string Schema = "ch.architecture.baseline/1";
    private const int MaxBytes = 32 * 1024 * 1024;
    private sealed record Identity(string Rule, string Severity, string File, string Subject, string? Detail);
    private sealed record Entry(Identity Key, int Count);
    private sealed record Document(string Schema, string Policy, string? Project, string? Solution, string[] Covered, Entry[] Findings);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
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
            if (file.Exists || Directory.Exists(path)) throw Invalid($"Refusing to replace {path}. Use baseline diff first.");
        }
        else if (!file.Exists || file.Length > MaxBytes) throw Invalid($"Expected an existing baseline up to 32 MiB at {path}.");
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
        if (key.Rule == "AR004") return covered.Contains(key.Rule) && key.Severity == "error" && key.Detail == null;
        if (key.Detail is not { Length: 64 } || !key.Detail.All(char.IsAsciiHexDigitLower)) return false;
        return key.Rule switch
        {
            "AR002" or "FC012" => covered.Contains(key.Rule) && key.Severity == "error",
            "FC012U" => covered.Contains(key.Rule) && key.Severity is "warning" or "error",
            "FC012M" or "FC012G" or "SPEC007" => covered.Contains("FC012") && key.Severity == "warning",
            _ => false
        };
    }

    private static Identity Identify(Diagnostic d, string[] covered)
    {
        if (d is not { File: { } file, Anchor: { } anchor, Count: null })
            throw Invalid("Missing individual finding evidence.");
        var key = new Identity(d.Id, d.Severity, file, anchor.Subject, anchor.Detail);
        if (!Valid(key, covered)) throw Invalid($"Unsupported identity for {d.Id} in {file}.");
        return key;
    }

    public int Finish(Report report, string policy, bool acceptNew, string format)
    {
        if (report.Summary != null) throw Invalid("Cannot baseline a summarized report.");
        var covered = report.Covered.Order(StringComparer.Ordinal).ToArray();
        if (previous != null && (previous.Policy != policy || previous.Project != report.Project ||
            previous.Solution != report.Solution || !previous.Covered.SequenceEqual(covered)))
            throw Invalid("Baseline policy, target or rule coverage differs. Use a separate baseline.");
        var before = previous?.Findings.ToDictionary(e => e.Key, e => e.Count) ?? [];
        var groups = report.Diagnostics.ToLookup(d => Identify(d, covered));
        var after = groups.ToDictionary(g => g.Key, g => g.Count());
        var keys = before.Keys.Union(after.Keys).OrderBy(k => k.File, StringComparer.Ordinal)
            .ThenBy(k => k.Rule, StringComparer.Ordinal).ThenBy(k => k.Subject, StringComparer.Ordinal)
            .ThenBy(k => k.Severity, StringComparer.Ordinal).ThenBy(k => k.Detail, StringComparer.Ordinal).ToArray();
        var counts = keys.Select(k => new Occurrences(before.GetValueOrDefault(k), after.GetValueOrDefault(k))).ToArray();
        var comparison = Engine.CompareBaseline([.. counts], acceptNew || action == "create");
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
        if (bytes.Length > MaxBytes) throw Invalid("Baseline exceeds 32 MiB.");
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        CheckPath(path, original == null);
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream) stream.Write(bytes);
            CheckPath(path, original == null);
            if (original != null && !original.SequenceEqual(File.ReadAllBytes(path)))
                throw Invalid("Baseline changed during scan.");
            if (original != null && original.SequenceEqual(bytes)) return false;
            File.Move(temp, path, overwrite: original != null);
            return true;
        }
        finally { File.Delete(temp); }
    }
}
