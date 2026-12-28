using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Architecture.Policy;

namespace ChArch;

internal static class SolutionCheck
{
    // Ask MSBuild for evaluated direct items only. Do not build the graph: a cycle would
    // terminate the build before the policy engine could give the user a cycle path.
    private static async Task<string[]> Observe(string project, string solution)
    {
        var temp = Directory.CreateTempSubdirectory("ch-solution-");
        try
        {
            var path = Path.Combine(temp.FullName, "inventory.json");
            var directory = Path.GetDirectoryName(Path.GetFullPath(solution)) + Path.DirectorySeparatorChar;
            var info = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "msbuild", project, "-nologo", "-p:Configuration=Release", "-p:SolutionDir=" + directory,
                    "-getProperty:MSBuildProjectFullPath,TargetFrameworks", "-getItem:ProjectReference",
                    "-getResultOutputFile:" + path }
            };
            using var child = Process.Start(info) ?? throw new Problem("AR006", "Cannot start MSBuild.");
            var output = Compiler.ReadError(child.StandardOutput);
            var error = Compiler.ReadError(child.StandardError);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try { await Task.WhenAll(output, error, child.WaitForExitAsync()).WaitAsync(deadline.Token); }
            catch (OperationCanceledException)
            {
                if (!child.HasExited) child.Kill(entireProcessTree: true);
                throw new Problem("AR006", "MSBuild evaluation timed out.");
            }
            if (child.ExitCode != 0 || !File.Exists(path))
                throw new Problem("AR006", await error ?? await output ?? "MSBuild evaluation failed.");
            using var data = JsonDocument.Parse(File.ReadAllBytes(path), new() { AllowDuplicateProperties = false });
            var properties = data.RootElement.GetProperty("Properties");
            if (properties.GetProperty("MSBuildProjectFullPath").GetString() != Path.GetFullPath(project))
                throw new Problem("AR006", "MSBuild reported a different project.");
            if (properties.GetProperty("TargetFrameworks").GetString() != "")
                throw new Problem("AR006", "Multi-target projects require per-framework evaluation.");
            return Compiler.References(data.RootElement.GetProperty("Items"), afterBuild: false).Paths;
        }
        finally { temp.Delete(recursive: true); }
    }

    // A fresh snapshot has no obj folder. Without it MSBuild silently skips the props and targets of packages,
    // which can add references. Returns the first error, because a project cycle also stops NuGet.
    public static async Task<string?> Restore(string solution)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "restore", solution, "-p:Configuration=Release", "-nodeReuse:false", "--verbosity", "quiet" }
        };
        using var child = Process.Start(info) ?? throw new Problem("AR006", "Cannot start dotnet restore.");
        var output = Compiler.ReadError(child.StandardOutput);
        var error = Compiler.ReadError(child.StandardError);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(270));
        try { await Task.WhenAll(output, error, child.WaitForExitAsync()).WaitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            return "Timed out after 270 seconds.";
        }
        return child.ExitCode == 0 ? null : await output ?? await error ?? "Check the package feeds.";
    }

    public static async Task<Report> Run(SolutionPolicy policy, bool baseline)
    {
        var projects = policy.Projects;
        var observed = new List<ProjectEdges>();
        var diagnostics = new List<Diagnostic>();
        foreach (var rule in projects)
        {
            try
            {
                var paths = await Observe(rule.Project, policy.FileName);
                observed.Add(new(rule.Project, paths));
                foreach (var path in paths)
                    if (!Engine.AllowsProject(rule.Allowed, path))
                        diagnostics.Add(new("AR004", "error", $"Forbidden direct reference from {rule.Project} to {path}.", rule.Project, Anchor: new(path)));
            }
            catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException or JsonException
                or KeyNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                diagnostics.Add(new("AR006", "error", $"Incomplete reference inventory for {rule.Project}. {e.Message}", rule.Project));
            }
        }

        if (observed.Count != projects.Length)
            return new("check-failed", 2, null, [], [.. diagnostics], Solution: policy.FileName);

        // References leaving the solution are already AR004. They have no vertex here.
        var indices = projects.Select((p, i) => (p.Project, i)).ToDictionary(p => p.Project, p => p.i, StringComparer.Ordinal);
        var graph = observed.Select(row => row.References.Where(indices.ContainsKey)
            .Select(target => indices[target]).ToImmutableArray()).ToImmutableArray();
        foreach (var members in Engine.FindCycleGroups(graph))
        {
            var edges = Engine.Within(graph, members);
            // One example path is enough to act on. A baseline tracks each reference inside the group, so that
            // a new cycle always adds a finding and removing a reference never does.
            if (baseline)
                diagnostics.AddRange(from source in members
                    from target in edges[source]
                    select new Diagnostic("AR002", "error",
                        $"Reference from {projects[source].Project} to {projects[target].Project} is part of a project cycle.",
                        projects[source].Project, Anchor: new(projects[target].Project)));
            else
            {
                var cycle = Engine.FindCycle(edges);
                diagnostics.Add(new("AR002", "error", "Project cycle: " +
                    string.Join(" -> ", cycle.Select(i => projects[i].Project)), projects[cycle[0]].Project));
            }
        }
        var blocked = diagnostics.Count != 0;
        return new(blocked ? "block" : "pass", blocked ? 1 : 0, null, ["AR002", "AR004"],
            [.. diagnostics], Solution: policy.FileName, Projects: [.. observed]);
    }
}
