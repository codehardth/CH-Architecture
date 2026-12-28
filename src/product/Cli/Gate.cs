using Architecture.Policy;

namespace ChArch;

internal sealed record GateResult(string Base, string Head, string BaseStatus, string HeadStatus, Difference Total);

internal static class Gate
{
    private static Problem Invalid(string reason) => new("GATE002", reason);

    // Only the CLI changes directory, sequentially and for the duration of one scan.
    // All existing policy, adapter and MSBuild paths stay relative to the snapshot.
    private static async Task<(Report Report, Unresolved Mode)> Scan(string folder, string policy, byte[] expected)
    {
        var root = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = folder;
            var (node, bytes) = Configuration.Document(policy);
            if (!expected.SequenceEqual(bytes)) throw Invalid("Policy changed before the scan.");
            var mode = Unresolved.Block;
            Report report;
            if (Configuration.IsSolution(node))
                report = await SolutionCheck.Run(await SolutionPolicy.Read(node), baseline: true);
            else
            {
                var core = Configuration.Core(node, policy);
                mode = core.Unresolved;
                report = await Adapter.Check(core, bytes, baseline: true);
            }
            if (!expected.SequenceEqual(File.ReadAllBytes(policy))) throw Invalid("Policy changed during the scan.");
            return (report, mode);
        }
        finally { Environment.CurrentDirectory = root; }
    }

    private static byte[] PolicyBytes(string folder, string policy)
    {
        var root = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = folder;
            Configuration.PolicyPath(policy);
            return File.ReadAllBytes(policy);
        }
        finally { Environment.CurrentDirectory = root; }
    }

    public static async Task<Report> Run(string basis, string? head, string policy)
    {
        var temp = Directory.CreateTempSubdirectory("ch-gate-");
        var stage = "revisions";
        try
        {
            var ids = await GitSnapshot.Resolve(basis, head);
            var before = Path.Combine(temp.FullName, "base");
            var after = Path.Combine(temp.FullName, "head");
            stage = $"base {ids.Base}";
            await GitSnapshot.Extract(ids.Base, before);
            var bytes = PolicyBytes(before, policy);
            stage = $"head {ids.Head}";
            await GitSnapshot.Extract(ids.Head, after);
            if (!bytes.SequenceEqual(PolicyBytes(after, policy)))
                throw Invalid($"Selected policy {policy} differs between commits. Review policy changes separately.");

            stage = $"base {ids.Base}";
            var (previous, _) = await Scan(before, policy, bytes);
            if (previous.Exit == 2) return Failed(previous, stage);
            stage = $"head {ids.Head}";
            var (current, mode) = await Scan(after, policy, bytes);
            if (current.Exit == 2) return Failed(current, stage);
            if (previous.Project != current.Project || previous.Solution != current.Solution ||
                !previous.Covered.SequenceEqual(current.Covered))
                throw Invalid("Gate requires the same target and rule coverage on both commits.");

            var (total, additions) = Baseline.Additions(previous, current);
            var (status, exit) = Adapter.Decide(mode, additions);
            return new(status, exit, current.Project, current.Covered, additions, Solution: current.Solution,
                Gate: new(ids.Base, ids.Head, previous.Status, current.Status, total));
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
