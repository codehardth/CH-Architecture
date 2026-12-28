using System.Collections.Immutable;

namespace Architecture.Policy;

public enum Unresolved { Review, Block }
public sealed record Finding(string Id, string Severity);

public static partial class Engine
{
    // Exact, repository-relative paths. The shell materializes the Release inventory first.
    public static bool AllowsProject(ImmutableArray<string> allowed, string project)
    {
        foreach (var candidate in allowed)
            if (candidate == project) return true;
        return false;
    }

    public static Decision DecideFindings(Unresolved mode, ImmutableArray<Finding> findings)
    {
        if (findings.IsDefault || mode is not (Unresolved.Review or Unresolved.Block))
            return new CheckFailed("purity", "invalid-evidence");
        Decision result = new Pass();
        foreach (var finding in findings) result = Stronger(result, Classify(finding, mode));
        return result;
    }

    private static Decision Classify(Finding finding, Unresolved mode)
    {
        if (finding is null || string.IsNullOrWhiteSpace(finding.Id) || finding.Severity is not ("error" or "warning"))
            return new CheckFailed("diagnostics", "invalid-finding");
        var id = finding.Id;
        if (id is "AR006" or "DU000" || id.StartsWith("AD", StringComparison.Ordinal) ||
            (id.StartsWith("CS", StringComparison.Ordinal) && finding.Severity == "error"))
            return new CheckFailed("diagnostics", id);
        if (finding.Severity == "error" || mode == Unresolved.Block)
            return new Block("diagnostics", id);
        return new Review("diagnostics", id);
    }
}
