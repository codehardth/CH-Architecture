using System.Diagnostics;
using System.Text.Json;

namespace ChArch;

internal sealed record Diagnostic(string Id, string Severity, string Message, string? File = null, int Line = 0, int Column = 0);
internal sealed record Receipt(string Project, int BuildExit, string[] Rules, Diagnostic[] Diagnostics);

internal static class Compiler
{
    public static readonly string[] Required = ["FC012", "FC012U"];

    public static async Task<Receipt> Build(string project)
    {
        Configuration.RequireReference(project);
        var temp = Directory.CreateTempSubdirectory("ch-arch-");
        try
        {
            var report = Path.Combine(temp.FullName, "compiler.sarif");
            var info = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "build", project, "--configuration", "Release", "--no-incremental",
                    "--nologo", "--verbosity", "quiet", "-m:1", "-p:UseSharedCompilation=false",
                    "-p:ChArchProject=" + Path.GetFullPath(project), "-p:ChArchReport=" + report }
            };
            using var child = Process.Start(info) ?? throw new Problem("AR006", "Could not start dotnet build.");
            // Build output may contain arbitrary text and must never enter the JSON channel.
            await Task.WhenAll(child.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
                child.StandardError.BaseStream.CopyToAsync(Stream.Null), child.WaitForExitAsync());
            if (!File.Exists(report))
                throw new Problem("AR006", "No compiler report. Check package restore, the selected target and dotnet build -c Release.");
            using var doc = JsonDocument.Parse(File.ReadAllText(report));
            return Read(doc.RootElement.GetProperty("runs").EnumerateArray().Single(), project, child.ExitCode);
        }
        finally { temp.Delete(recursive: true); }
    }

    private static Diagnostic Locate(JsonElement row, string id, string severity)
    {
        var loc = row.GetProperty("locations")[0].GetProperty("physicalLocation");
        var uri = new Uri(loc.GetProperty("artifactLocation").GetProperty("uri").GetString()!);
        var region = loc.GetProperty("region");
        return new(id, severity, row.GetProperty("message").GetProperty("text").GetString()!,
            Path.GetRelativePath(".", uri.LocalPath).Replace('\\', '/'),
            region.GetProperty("startLine").GetInt32(), region.GetProperty("startColumn").GetInt32());
    }

    private static IOrderedEnumerable<Diagnostic> Sort(IEnumerable<Diagnostic> items) =>
        items.OrderBy(d => d.File, StringComparer.Ordinal).ThenBy(d => d.Line).ThenBy(d => d.Column)
            .ThenBy(d => d.Id, StringComparer.Ordinal).ThenBy(d => d.Message, StringComparer.Ordinal);

    // Source suppressions, including those in generated files, keep their location in the report.
    // Return one entry per file and rule. Project settings leave no location behind.
    private static Diagnostic[] Suppressed(JsonElement run)
    {
        var hidden = new List<Diagnostic>();
        foreach (var row in run.GetProperty("results").EnumerateArray())
            if (row.GetProperty("ruleId").GetString() is "FC012" or "FC012U" &&
                (row.TryGetProperty("suppressions", out _) || row.TryGetProperty("suppressionStates", out _)))
                hidden.Add(Locate(row, row.GetProperty("ruleId").GetString()!, "error"));
        return Sort(hidden).GroupBy(d => (d.File, d.Id)).Select(g => g.First() with
        {
            Id = "AR006", Message = $"Suppressed {g.Key.Id}, {g.Count()} in this file. First: {g.First().Message}"
        }).ToArray();
    }

    private static Receipt Read(JsonElement run, string project, int exit)
    {
        var hidden = Suppressed(run);
        if (hidden.Length != 0) throw new Problem("AR006", "Suppressed findings in source.", hidden);
        var executed = new List<string>();
        foreach (var rule in run.GetProperty("tool").GetProperty("driver").GetProperty("rules").EnumerateArray())
        {
            var id = rule.GetProperty("id").GetString()!;
            if (!Required.Contains(id)) continue;
            var properties = rule.GetProperty("properties");
            if (properties.TryGetProperty("isEverSuppressed", out var suppressed) && suppressed.ToString() == "true")
                throw new Problem("AR006", $"Suppressed {id} by project or analyzer settings. Check NoWarn, .editorconfig and .globalconfig.");
            if (properties.TryGetProperty("executionTimeInSeconds", out _)) executed.Add(id);
        }
        if (!executed.Order().SequenceEqual(Required))
            throw new Problem("AR006", "Missing analyzer execution evidence for FC012 or FC012U.");
        if (run.TryGetProperty("invocations", out var invocations))
        foreach (var invocation in invocations.EnumerateArray())
        {
            if (!invocation.TryGetProperty("ruleConfigurationOverrides", out var overrides)) continue;
            foreach (var entry in overrides.EnumerateArray())
            {
                var id = entry.GetProperty("descriptor").GetProperty("id").GetString();
                if (id is not ("FC012" or "FC012U")) continue;
                var setting = entry.GetProperty("configuration");
                if (setting.TryGetProperty("enabled", out var enabled) && !enabled.GetBoolean() ||
                    setting.TryGetProperty("level", out var level) && level.GetString() != "error" &&
                    !(id == "FC012U" && level.GetString() == "warning"))
                    throw new Problem("AR006", "Disabled or downgraded " + id);
            }
        }
        var findings = new List<Diagnostic>();
        foreach (var row in run.GetProperty("results").EnumerateArray())
        {
            var id = row.GetProperty("ruleId").GetString()!;
            var severity = row.TryGetProperty("level", out var l) ? l.GetString()! : "warning";
            if (id.StartsWith("AD", StringComparison.Ordinal) || id is "CS8032" or "CS8034" or "CS9057")
                throw new Problem("AR006", "Analyzer failure " + id);
            if (!Required.Contains(id))
            {
                if (severity == "error") throw new Problem("AR006", "Compilation failed with " + id + ". Run dotnet build -c Release.");
                continue;
            }
            if (severity != "error" && !(id == "FC012U" && severity == "warning"))
                throw new Problem("AR006", "Downgraded " + id);
            findings.Add(Locate(row, id, severity));
        }
        if ((exit != 0) != findings.Any(d => d.Severity == "error"))
            throw new Problem("AR006", "Build exit disagrees with analyzer results. Run dotnet build -c Release.");
        return new(project, exit, Required, Sort(findings).ToArray());
    }
}
