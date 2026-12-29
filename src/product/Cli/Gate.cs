using Architecture.Policy;

namespace ChArch;

// Base is the commit that was scanned. RequestedBase is the --base argument, which can be ahead of it.
internal sealed record GateResult(string Base, string RequestedBase, string Head, string BaseStatus, string HeadStatus,
    Difference Total, int Moved, bool PolicyChanged);

internal static class Gate
{
    private static Problem Invalid(string reason) => new("GATE002", reason);

    private static Problem Unrestored(string reason) =>
        new("AR006", $"Package restore failed, so references added by packages are unknown. {reason}");

    // Only the CLI changes directory, sequentially and for the duration of one scan.
    // All existing policy, adapter and MSBuild paths stay relative to the snapshot.
    private static async Task<(Report Report, Unresolved Mode, string? Unrestored)> Scan(string folder, string policy, byte[] expected, DateOnly? today)
    {
        var root = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = folder;
            var (node, bytes) = Configuration.Document(policy);
            if (!expected.SequenceEqual(bytes)) throw Invalid("Policy changed before the scan.");
            var mode = Unresolved.Block;
            string? unrestored = null;
            Report report;
            Permission[] permissions;
            if (Configuration.IsSolution(node))
            {
                var solution = await SolutionPolicy.Read(node);
                permissions = solution.Permissions;
                if (today.HasValue) Exceptions.RequireCurrent(permissions, today.Value, policy);
                var failure = await SolutionCheck.Restore(solution.FileName);
                report = await SolutionCheck.Run(solution, baseline: true);
                // NuGet cannot restore a cycle. The caller decides whether such partial evidence is enough.
                if (failure != null && report.Exit != 2)
                {
                    if (report.Diagnostics.All(d => d.Id != "AR002")) throw Unrestored(failure);
                    unrestored = failure;
                }
            }
            else
            {
                var core = Configuration.Core(node, policy);
                permissions = core.Permissions;
                if (today.HasValue) Exceptions.RequireCurrent(permissions, today.Value, policy);
                mode = core.Unresolved;
                report = await Adapter.Check(core, bytes, baseline: true);
            }
            if (!expected.SequenceEqual(File.ReadAllBytes(policy))) throw Invalid("Policy changed during the scan.");
            return (Exceptions.Apply(report, permissions, mode), mode, unrestored);
        }
        finally { Environment.CurrentDirectory = root; }
    }

    private static byte[] PolicyBytes(string folder, string policy)
    {
        var root = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = folder;
            // Validates the path first, so an invalid one is never described as missing.
            try { Configuration.PolicyPath(policy); }
            catch (Problem e) when (e.Code == "SPEC000" && !Path.Exists(policy))
            {
                throw Invalid($"Missing {policy}. Gate needs the policy on both commits. If the base branch has it, update this branch. " +
                    "To introduce a policy, use ch-arch check in that pull request.");
            }
            return File.ReadAllBytes(policy);
        }
        finally { Environment.CurrentDirectory = root; }
    }

    public static async Task<Report> Run(string basis, string? head, string policy, DateOnly today, HashSet<string>? protect)
    {
        var temp = Directory.CreateTempSubdirectory("ch-gate-");
        var stage = "revisions";
        try
        {
            var ids = await GitSnapshot.Resolve(basis, head);
            var before = Path.Combine(temp.FullName, "base");
            var after = Path.Combine(temp.FullName, "head");
            stage = $"base {ids.Base}";
            var oldFiles = await GitSnapshot.Extract(ids.Base, before);
            var trusted = PolicyBytes(before, policy);
            stage = $"head {ids.Head}";
            var newFiles = await GitSnapshot.Extract(ids.Head, after);
            var proposed = PolicyBytes(after, policy);
            var changed = !trusted.SequenceEqual(proposed);
            Diagnostic[] controls = protect == null ? [] : Guardrails.Review(oldFiles, newFiles, after, policy, protect);

            stage = $"base {ids.Base}";
            // Without its restored packages the base can only show fewer old findings, never hide a new one.
            // Reconstruct the historical allowance even after expiry. Removing it without fixing
            // the violation must surface a new finding. Only the proposed policy can permit a pass.
            var (previous, _, _) = await Scan(before, policy, trusted, null);
            if (previous.Exit == 2) return Failed(previous, stage);
            stage = $"head {ids.Head}";
            var (current, mode, unrestored) = await Scan(after, policy, proposed, today);
            if (current.Exit == 2) return Failed(current, stage);
            if ((previous.Solution == null) != (current.Solution == null))
                throw Invalid("Gate requires the same profile on both commits.");
            if (!changed && (previous.Project != current.Project || previous.Solution != current.Solution ||
                !previous.Covered.SequenceEqual(current.Covered)))
                throw Invalid("Gate requires the same target and rule coverage on both commits.");

            var (total, moved, additions) = Baseline.Additions(previous, current);
            var (status, exit) = Adapter.Decide(mode, additions);
            if (unrestored != null && exit != 1) throw Unrestored(unrestored);
            if (controls.Length != 0)
            {
                if (exit == 0) (status, exit) = ("review", 3);
                additions = [.. controls, .. additions];
            }
            if (changed)
            {
                // A looser policy can hide additions, so a person has to look even when nothing else was found.
                if (exit == 0) (status, exit) = ("review", 3);
                additions = [new("GATE003", "warning", "The policy changed. Each commit was scanned with its own policy. " +
                    "Review this change, because it can add or hide findings.", policy), .. additions];
            }
            return new(status, exit, current.Project, current.Covered, additions, Solution: current.Solution, Exceptions: current.Exceptions,
                Gate: new(ids.Base, ids.Requested, ids.Head, previous.Status, current.Status, total, moved, changed));
        }
        catch (Problem e) { throw new Problem(e.Code, $"{stage} · {e.Message}"); }
        catch (System.ComponentModel.Win32Exception) { throw new Problem("GATE001", "Cannot run Git. Check your installation."); }
        finally { temp.Delete(recursive: true); }
    }

    private static Report Failed(Report report, string stage) => report with
    {
        // Partial solution scans can include edges from earlier projects. They are not a comparison.
        Covered = [], Diagnostics = [.. report.Diagnostics.Where(d => d.Id != "AR004")
            .Select(d => d with { Message = $"{stage} · {d.Message}" })]
    };
}
