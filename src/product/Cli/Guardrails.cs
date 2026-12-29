using System.Text;
using System.Text.RegularExpressions;

namespace ChArch;

// Compare committed evidence before running either build. A signal requests review, never proves intent.
internal static class Guardrails
{
    private static readonly Regex Suppression = new(
        @"#\s*pragma\s+warning\s+disable\b|(?:Unconditional)?SuppressMessage(?:Attribute)?\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool ValidPath(string value) =>
        !value.StartsWith('-') && GitSnapshot.ValidPath(value);

    private static string? Protected(string path)
    {
        var lower = path.ToLowerInvariant();
        var name = Path.GetFileName(lower);
        if (name is "solution.yaml" or "architecture.yaml" or "solution.yml" or "architecture.yml")
            return "architecture policy";
        if (name == "baseline.json" || name.EndsWith(".baseline.json", StringComparison.Ordinal))
            return "baseline";
        if (name is ".editorconfig" or ".globalconfig" or "global.json" or "nuget.config" or "directory.build.rsp" ||
            name.EndsWith(".csproj.user", StringComparison.Ordinal) ||
            Path.GetExtension(lower) is ".csproj" or ".props" or ".targets" or ".ruleset" or ".globalconfig" or ".rsp" or ".sln" or ".slnx")
            return "build or analyzer configuration";
        if (lower.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            lower.StartsWith(".github/actions/", StringComparison.Ordinal) ||
            lower.StartsWith("ci/", StringComparison.Ordinal) ||
            name is "codeowners" or "azure-pipelines.yml" or "azure-pipelines.yaml" or "dotnet-tools.json" or "ch_agent.py")
            return "CI or tool control";
        return null;
    }

    private static bool NeedsInspection(string file)
    {
        if (new FileInfo(file).Length > 4 * 1024 * 1024) return true;
        try
        {
            var text = File.ReadAllText(file, new UTF8Encoding(false, true));
            return text.Contains('\0') || text.Contains("\\u", StringComparison.Ordinal) ||
                text.Contains("\\U", StringComparison.Ordinal) || Suppression.IsMatch(text);
        }
        catch (DecoderFallbackException) { return true; }
    }

    public static Diagnostic[] Review(Dictionary<string, GitSnapshot.Entry> before, Dictionary<string, GitSnapshot.Entry> after,
        string directory, string policy, HashSet<string> protect)
    {
        var results = new List<Diagnostic>();
        foreach (var path in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            var previous = before.GetValueOrDefault(path);
            var current = after.GetValueOrDefault(path);
            if (previous == current) continue;
            if (path == policy)
            {
                // GATE003 covers the selected policy's content, independently of its Git mode.
                if (previous?.Mode != current?.Mode)
                    results.Add(new("GATE004", "warning", "Review the changed policy file mode before merging.", path));
                continue;
            }
            var kind = protect.Contains(path) ? "explicitly protected file" : Protected(path);
            if (kind != null)
                results.Add(new("GATE004", "warning", $"Review the changed {kind} before merging.", path));
            if (current != null && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                NeedsInspection(Path.Combine(directory, path)))
                results.Add(new("GATE005", "warning", "Inspect changed C# for possible suppression or ambiguous source.", path));
        }
        return [.. results];
    }
}
