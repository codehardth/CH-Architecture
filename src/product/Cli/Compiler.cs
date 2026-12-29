using Architecture.Discovery;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace ChArch;

// Operation is Detail without the file, so that the gate can recognise a finding that moved.
// File replaces the reported path in the identity when that path is not stable.
internal sealed record Anchor(string Subject, string? Detail = null, string? Operation = null, string? File = null);
internal sealed record Diagnostic(string Id, string Severity, string Message, string? File = null, int Line = 0, int Column = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? SelfType = null,
    // Set only in a summarized report, where one entry stands for this many findings.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? Count = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Anchor? Anchor = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    FindingSite? Site = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guidance? Guidance = null)
{
    // Every report groups findings the same way. A rule alone does not tell a clock read from a write.
    [System.Text.Json.Serialization.JsonIgnore]
    public string Category => Site?.Kind ?? Guidance?.Category ??
        (Id is "FC012" or "FC012U" && Message.Split(": ", 2) is [var reason, _] ? reason : Id);
}
// Findings in the output of one source generator. Forbidden counts those that are FC012 in ordinary source.
internal sealed record Generator(string Name, int Findings, int Forbidden, Diagnostic First);
internal sealed record ProjectInventory(string[] Paths, int? Count);
internal sealed record Receipt(string Project, int BuildExit, string[] Rules, Diagnostic[] Diagnostics, Generator[] Generators,
    Unmatched[] Unmatched, int Findings, ProjectInventory? References = null)
{
    // The first location per file and rule, with a count. Entity types stay apart because the policy treats them differently.
    public Receipt Summarize() => this with
    {
        Diagnostics = [.. Diagnostics.GroupBy(d => (d.File, d.Id, d.Severity, d.SelfType)).Select(g => g.First() with { Count = g.Count() })]
    };
}
// A name in the purity policy that no eligible class carries.
internal sealed record Unmatched(string Name, string Reason);

internal static class Compiler
{
    public static readonly string[] Required = ["FC012", "FC012U"];

    // Consumers (including our own self-check) may already import a custom target.
    // Replacing it can silently change references or the set of files under review.
    internal static async Task AddExtension(ProcessStartInfo build, string project, string targets)
    {
        string[] hooks = ["CustomAfterMicrosoftCSharpTargets", "CustomAfterMicrosoftCommonTargets"];
        using var child = Process.Start(new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "msbuild", project, "-nologo", "-p:Configuration=Release",
                "-getProperty:" + string.Join(',', hooks) }
        }) ?? throw new Problem("AR006", "Cannot inspect MSBuild imports.");
        var output = child.StandardOutput.ReadToEndAsync();
        var error = ReadError(child.StandardError);
        await Task.WhenAll(output, error, child.WaitForExitAsync());
        if (child.ExitCode != 0) throw new Problem("AR006", await error ?? "Cannot inspect MSBuild imports.");
        using var doc = JsonDocument.Parse(await output);
        var directory = Path.GetDirectoryName(Path.GetFullPath(project))!;
        foreach (var hook in hooks)
        {
            var current = doc.RootElement.GetProperty("Properties").GetProperty(hook).GetString();
            if (!string.IsNullOrEmpty(current) && File.Exists(Path.Combine(directory, current.Replace('\\', '/'))))
                continue;
            // An MSBuild command-line property is global and would override a referenced
            // project's own import. An environment default lets each project set its hook.
            build.Environment[hook] = targets;
            return;
        }
        throw new Problem("AR006", "Both custom MSBuild imports are in use. Cannot inject discovery without replacing one.");
    }

    internal sealed record Assessment(Receipt Receipt, Inventory? Inventory, string Framework, string? Inputs);

    public static async Task<Receipt> Build(Policy policy, bool baseline, string? expectedInputs)
    {
        await Configuration.RequireReference(policy);
        var build = await Compile(policy, baseline, null, false, expectedInputs != null);
        if (build.Inputs != expectedInputs)
            throw new Problem("ADOPT002", "Adoption and baseline build inputs disagree. Review the build configuration.");
        return build.Receipt;
    }

    // Adoption is observational. Never use its bundled analyzer for check, gate or baseline.
    internal static Task<Assessment> Assess(Policy policy, Marker[] markers, bool bundled, bool compareInputs, string[] proposed) =>
        Compile(policy, true, markers, bundled, compareInputs, proposed);

    // Compare the selected project's Release inputs even if a conditional import changes
    // only files with no findings. The ordinary recheck does not load discovery.
    private static string Inputs(JsonElement properties, JsonElement items, ProjectInventory references)
    {
        var sources = items.GetProperty("Compile").EnumerateArray()
            .Select(i => i.GetProperty("FullPath").GetString()!).Order(StringComparer.Ordinal)
            .Select(path =>
            {
                using var file = File.OpenRead(path);
                return new { path, hash = Convert.ToHexStringLower(SHA256.HashData(file)) };
            });
        return Baseline.Digest(properties.GetProperty("TargetFramework").GetString()!,
            properties.GetProperty("AssemblyName").GetString()!, properties.GetProperty("DefineConstants").GetString()!,
            JsonSerializer.Serialize(references.Paths), JsonSerializer.Serialize(sources));
    }

    // Proposed entities only label their own writes in the receipt. The policy in use still decides.
    private static async Task<Assessment> Compile(Policy policy, bool baseline, Marker[]? markers, bool bundled,
        bool compareInputs, string[]? proposed = null)
    {
        var (project, entities) = (policy.Project, policy.ReviewEntities);
        var checkReferences = policy.AllowedProjects != null || markers != null || compareInputs;
        var temp = Directory.CreateTempSubdirectory("ch-arch-");
        try
        {
            var report = Path.Combine(temp.FullName, "compiler.sarif");
            var evaluated = Path.Combine(temp.FullName, "build.json");
            var info = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "build", project, "--configuration", "Release", "--no-incremental",
                    "--nologo", "--verbosity", "quiet", "-m:1", "-p:UseSharedCompilation=false",
                    "-p:ChArchProject=" + Path.GetFullPath(project), "-p:ChArchReport=" + report,
                    "-p:ChArchEntities=" + string.Join('|', entities.Select(e => e.Name)),
                    compareInputs ? "-getProperty:ChArchGeneratedPath,TargetFramework,AssemblyName,DefineConstants"
                        : "-getProperty:ChArchGeneratedPath,TargetFramework",
                    checkReferences ? "-getItem:Compile,Analyzer,ProjectReference" : "-getItem:Compile,Analyzer",
                    "-getResultOutputFile:" + evaluated }
            };
            if (baseline) info.ArgumentList.Add("-p:ChArchBaseline=true");
            if (markers != null)
            {
                File.WriteAllText(Path.Combine(temp.FullName, "ch-arch-markers.json"), JsonSerializer.Serialize(markers));
                await AddExtension(info, project, Path.Combine(AppContext.BaseDirectory, "adoption", "Adoption.targets"));
                info.ArgumentList.Add("-p:ChDiscoveryDir=" + temp.FullName);
                info.ArgumentList.Add("-p:ChAdoptBundled=" + (bundled ? "true" : "false"));
            }
            using var child = Process.Start(info) ?? throw new Problem("AR006", "Could not start dotnet build.");
            // Build output may contain arbitrary text and must never enter the JSON channel as is.
            var output = ReadError(child.StandardOutput);
            var error = ReadError(child.StandardError);
            await Task.WhenAll(output, error, child.WaitForExitAsync());
            if (!File.Exists(report))
                throw new Problem("AR006", "No compiler report. " + (await output ?? await error ??
                    "Check package restore, the selected target and dotnet build -c Release."));
            using var doc = JsonDocument.Parse(File.ReadAllText(report));
            var run = doc.RootElement.GetProperty("runs").EnumerateArray().Single();
            var receipt = Read(run, project, child.ExitCode, [.. entities.Select(e => e.Name), .. proposed ?? []], baseline);
            if (!File.Exists(evaluated)) throw new Problem("AR006", "Missing build-time analyzer inventory.");
            using var inventory = JsonDocument.Parse(File.ReadAllText(evaluated));
            var items = inventory.RootElement.GetProperty("Items");
            RequireAnalyzer(items.GetProperty("Analyzer"), bundled);
            var discovery = markers == null ? null : DiscoveryCommand.ReadInventory(
                run.GetProperty("results").EnumerateArray(), new Problem("ADOPT001", "Missing discovery evidence."));
            var properties = inventory.RootElement.GetProperty("Properties");
            var framework = properties.GetProperty("TargetFramework").GetString();
            var references = checkReferences ? References(items) : null;
            return new(receipt with
            {
                Generators = Generators(run, inventory.RootElement, baseline),
                References = references
            }, discovery, framework ?? "", compareInputs ? Inputs(properties, items, references!) : null);
        }
        finally { temp.Delete(recursive: true); }
    }

    // The SDK target that adds indirect references to ProjectReference during a build.
    private const string Indirect = "Microsoft.PackageDependencyResolution";

    // Observe direct Release references from the same build, including imports and unused references.
    internal static ProjectInventory References(JsonElement items, bool afterBuild = true)
    {
        if (!items.TryGetProperty("ProjectReference", out var references) || references.ValueKind != JsonValueKind.Array)
            throw new Problem("AR006", "Missing ProjectReference inventory.");
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var item in references.EnumerateArray())
        {
            if (afterBuild && Configuration.Metadata(item, "DefiningProjectName") == Indirect) continue;
            var path = Configuration.Metadata(item, "FullPath");
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new Problem("AR006", "Invalid ProjectReference path.");
            paths.Add(Path.GetRelativePath(".", path).Replace(Path.DirectorySeparatorChar, '/'));
        }
        return new([.. paths], paths.Count);
    }

    // A later import or target can override the version seen during project evaluation.
    private static void RequireAnalyzer(JsonElement analyzers, bool bundled)
    {
        var matches = analyzers.EnumerateArray().Where(item =>
            Configuration.Package.Equals(Configuration.Metadata(item, "NuGetPackageId"), StringComparison.OrdinalIgnoreCase) ||
            (Configuration.Package + ".dll").Equals(Path.GetFileName(Configuration.Metadata(item, "Identity")),
                StringComparison.OrdinalIgnoreCase)).ToArray();
        if (bundled)
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "adoption", Configuration.Package + ".dll");
            if (matches is not [var local] || Configuration.Metadata(local, "FullPath") != expected)
                throw new Problem("AR006", "Expected exactly the bundled adoption analyzer.");
            return;
        }
        if (matches is not [var analyzer] ||
            !Configuration.Package.Equals(Configuration.Metadata(analyzer, "NuGetPackageId"), StringComparison.OrdinalIgnoreCase))
            throw new Problem("AR006", $"Expected one resolved analyzer from {Configuration.Package} {Configuration.Version}.");
        var version = Configuration.Metadata(analyzer, "NuGetPackageVersion");
        if (version != Configuration.Version)
            throw new Problem("AR006", $"Expected {Configuration.Package} {Configuration.Version}, resolved {version ?? "unknown"}.");
    }

    // Drain both streams concurrently, retaining only a bounded diagnostic.
    public static async Task<string?> ReadError(StreamReader reader)
    {
        string? first = null;
        while (await reader.ReadLineAsync() is { } line)
            first ??= FirstError(line);
        return first;
    }

    public static string? FirstError(string output)
    {
        var match = System.Text.RegularExpressions.Regex.Match(output, @"\berror ([A-Z]+[0-9]+: [^\r\n]+)");
        if (!match.Success) return null;
        var text = System.Text.RegularExpressions.Regex.Replace(match.Groups[1].Value, @"\s*\[[^\]]*proj\]\s*$", "");
        return text.Length > 400 ? text[..400] + "…" : text;
    }

    private static Diagnostic Locate(JsonElement row, string id, string severity)
    {
        var loc = row.GetProperty("locations")[0].GetProperty("physicalLocation");
        var uri = new Uri(loc.GetProperty("artifactLocation").GetProperty("uri").GetString()!, UriKind.RelativeOrAbsolute);
        var region = loc.GetProperty("region");
        return new(id, severity, row.GetProperty("message").GetProperty("text").GetString()!,
            Path.GetRelativePath(".", uri.IsAbsoluteUri ? uri.LocalPath : Uri.UnescapeDataString(uri.OriginalString)).Replace('\\', '/'),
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

    private const string InGenerated = "FC012G";

    // The compiler lays generator output out as <assembly>/<type>/<file>. A file that is also a Compile
    // item was put there by hand and gets no credit for its location.
    private static Generator[] Generators(JsonElement run, JsonElement inventory, bool baseline)
    {
        var rows = run.GetProperty("results").EnumerateArray()
            .Where(r => r.GetProperty("ruleId").GetString() == InGenerated).ToArray();
        if (rows.Length == 0) return [];
        // Re-evaluating without building can omit sources added by a late target.
        var root = inventory.GetProperty("Properties").GetProperty("ChArchGeneratedPath").GetString()!;
        var written = inventory.GetProperty("Items").GetProperty("Compile").EnumerateArray()
            .Select(i => Path.GetFullPath(i.GetProperty("FullPath").GetString()!)).ToHashSet(StringComparer.Ordinal);
        var found = new List<(string Name, Diagnostic Finding)>();
        foreach (var row in rows)
        {
            if ((row.TryGetProperty("level", out var level) ? level.GetString() : "warning") != "note")
                throw new Problem("AR006", $"Changed severity of {InGenerated}. Use unresolved and acceptedGenerators in the selected policy.");
            // The displayed SARIF path can point to an unrelated file after #line.
            var origin = row.GetProperty("properties").GetProperty("customProperties");
            var finding = Physical(row, InGenerated, "warning", origin, out var file);
            var parts = Path.GetRelativePath(root, file).Replace('\\', '/').Split('/');
            if (written.Contains(file) || parts.Length < 3 || parts[0] == "..")
                throw new Problem("AR006", "Source file inside the generated output directory.",
                    [finding with { Id = "AR006", Severity = "error", Message = "Source file inside the generated output directory. " + finding.Message }]);
            if (baseline) finding = finding with { Anchor = Origin(origin, string.Join('/', parts)) };
            found.Add((parts[0], finding));
        }
        return [.. found.GroupBy(f => f.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var forbidden = g.Where(f => f.Finding.Message.StartsWith("FC012 ", StringComparison.Ordinal)).Select(f => f.Finding).ToArray();
            var first = Sort(forbidden.Length > 0 ? forbidden : g.Select(f => f.Finding)).First();
            if (baseline)
            {
                // A generator is one review decision. Include every operation, independent of output order.
                var details = g.Select(f => Baseline.Digest(f.Finding.Anchor!.Subject, f.Finding.Anchor.Detail!,
                    f.Finding.Message.StartsWith("FC012 ", StringComparison.Ordinal) ? "FC012" : "FC012U"));
                first = first with { Anchor = new(g.Key, Baseline.Digest(details.Order(StringComparer.Ordinal).ToArray()), File: g.Key) };
            }
            return new Generator(g.Key, g.Count(), forbidden.Length, first);
        })];
    }

    private static Diagnostic Physical(JsonElement row, string id, string severity, JsonElement origin, out string file)
    {
        var physical = origin.GetProperty("chTree").GetString();
        if (string.IsNullOrWhiteSpace(physical) || !Path.IsPathFullyQualified(physical) ||
            !int.TryParse(origin.GetProperty("chLine").GetString(), out var line) || line < 1 ||
            !int.TryParse(origin.GetProperty("chColumn").GetString(), out var column) || column < 1)
            throw new Problem("AR006", "Missing physical source origin.");
        file = Path.GetFullPath(physical);
        return new(id, severity, row.GetProperty("message").GetProperty("text").GetString()!,
            Path.GetRelativePath(".", file).Replace('\\', '/'), line, column);
    }

    private static Anchor Origin(JsonElement metadata, string file)
    {
        var member = metadata.GetProperty("chMember").GetString();
        if (string.IsNullOrWhiteSpace(member)) throw new Problem("AR006", "Missing baseline member.");
        var (reason, detail) = (metadata.GetProperty("chReason").GetString()!, metadata.GetProperty("chDetail").GetString()!);
        return new(member, Baseline.Digest(file, reason, detail), Baseline.Digest(reason, detail));
    }

    private static Receipt Read(JsonElement run, string project, int exit, string[] entities, bool baseline)
    {
        var hidden = Suppressed(run);
        if (hidden.Length != 0) throw new Problem("AR006", "Suppressed findings in source.", hidden);
        var executed = new List<string>();
        foreach (var rule in run.GetProperty("tool").GetProperty("driver").GetProperty("rules").EnumerateArray())
        {
            var id = rule.GetProperty("id").GetString()!;
            if (!Required.Contains(id) && id != InGenerated) continue;
            var properties = rule.GetProperty("properties");
            // Generators often disable every warning in the files they write. Those findings are still in the
            // report. A project setting removes them, so only that kind hides anything.
            if (id == InGenerated && !(properties.TryGetProperty("suppressionKinds", out var kinds) &&
                kinds.EnumerateArray().Any(k => k.GetString() == "external")))
            {
                if (properties.TryGetProperty("executionTimeInSeconds", out _)) executed.Add(id);
                continue;
            }
            if (properties.TryGetProperty("isEverSuppressed", out var suppressed) && suppressed.ToString() == "true")
                throw new Problem("AR006", $"Suppressed {id} by project or analyzer settings. Check NoWarn, .editorconfig and .globalconfig.");
            if (properties.TryGetProperty("executionTimeInSeconds", out _)) executed.Add(id);
        }
        if (!executed.Order(StringComparer.Ordinal).SequenceEqual(["FC012", InGenerated, "FC012U"]))
            throw new Problem("AR006", "Missing analyzer execution evidence for FC012, FC012U or FC012G.");
        if (run.TryGetProperty("invocations", out var invocations))
        foreach (var invocation in invocations.EnumerateArray())
        {
            if (!invocation.TryGetProperty("ruleConfigurationOverrides", out var overrides)) continue;
            foreach (var entry in overrides.EnumerateArray())
            {
                var id = entry.GetProperty("descriptor").GetProperty("id").GetString();
                if (id is not ("FC012" or "FC012U" or InGenerated)) continue;
                var setting = entry.GetProperty("configuration");
                if (setting.TryGetProperty("enabled", out var enabled) && !enabled.GetBoolean() ||
                    setting.TryGetProperty("level", out var level) && level.GetString() != "error" &&
                    !(id == "FC012U" && level.GetString() == "warning") && !(id == InGenerated && level.GetString() == "note"))
                    throw new Problem("AR006", "Disabled or downgraded " + id);
            }
        }
        var findings = new List<Diagnostic>();
        var unmatched = new List<Unmatched>();
        foreach (var row in run.GetProperty("results").EnumerateArray())
        {
            var id = row.GetProperty("ruleId").GetString()!;
            var severity = row.TryGetProperty("level", out var l) ? l.GetString()! : "warning";
            if (id.StartsWith("AD", StringComparison.Ordinal) || id is "CS8032" or "CS8034" or "CS9057")
                throw new Problem("AR006", "Analyzer failure " + id);
            if (id == "FC012E")
            {
                var parts = row.GetProperty("message").GetProperty("text").GetString()!.Split(": ", 2);
                unmatched.Add(new(parts[0], parts[1]));
                continue;
            }
            if (!Required.Contains(id))
            {
                if (severity == "error") throw new Problem("AR006", "Compilation failed with " + id + ". Run dotnet build -c Release.");
                continue;
            }
            if (severity != "error" && !(id == "FC012U" && severity == "warning"))
                throw new Problem("AR006", "Downgraded " + id);
            Diagnostic diagnostic;
            if (baseline)
            {
                var metadata = row.GetProperty("properties").GetProperty("customProperties");
                diagnostic = Physical(row, id, severity, metadata, out _);
                diagnostic = diagnostic with { Anchor = Origin(metadata, diagnostic.File!) };
            }
            else diagnostic = Locate(row, id, severity);
            if (row.TryGetProperty("properties", out var props) &&
                props.TryGetProperty("customProperties", out var custom))
            {
                if (id == "FC012" && entities.Length != 0 && custom.TryGetProperty("chSelfType", out var type) &&
                    type.GetString() is string name && entities.Contains(name))
                    diagnostic = diagnostic with { SelfType = name };
                if (custom.TryGetProperty("chCategory", out var category) &&
                    custom.TryGetProperty("chOperation", out var operation) &&
                    custom.TryGetProperty("chSiteMember", out var member) &&
                    category.GetString() is { Length: > 0 } kind && operation.GetString() is { Length: > 0 } api &&
                    member.GetString() is { Length: > 0 } owner)
                    diagnostic = diagnostic with { Site = new(kind, owner, api) };
            }
            findings.Add(diagnostic);
        }
        if ((exit != 0) != findings.Any(d => d.Severity == "error"))
            throw new Problem("AR006", "Build exit disagrees with analyzer results. Run dotnet build -c Release.");
        return new(project, exit, Required, Sort(findings).ToArray(), [], [.. unmatched.OrderBy(u => u.Name, StringComparer.Ordinal)],
            findings.Count);
    }
}
