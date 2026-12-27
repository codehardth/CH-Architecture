using System.Collections.Immutable;
using Architecture.Specification;

namespace Architecture.Policy;

public sealed record Finding(string Id, string Severity);
// A missing observation is distinct from an observed empty set.
public sealed record Graph(Edges? Core, Edges? Infrastructure, Edges? Shell);
public sealed record Evidence(Graph References, Graph Uses, ImmutableArray<Finding> Diagnostics);

public static partial class Engine
{
    // A single Core project can supply purity evidence without claiming to observe a layer graph.
    public static Decision DecidePurity(Unresolved mode, ImmutableArray<Finding> findings)
    {
        if (findings.IsDefault || mode is not (Unresolved.Review or Unresolved.Block))
            return new CheckFailed("purity", "invalid-evidence");
        Decision result = new Pass();
        foreach (var finding in findings) result = Stronger(result, Classify(finding, mode));
        return result;
    }

    public static Decision Decide(FcisV1 spec, Evidence evidence)
    {
        if (spec is null || Consistency.Validate(spec) is not null)
            return new CheckFailed("fcis", "inconsistent-spec");
        if (evidence is not { References: not null, Uses: not null } || evidence.Diagnostics.IsDefault)
            return new CheckFailed("fcis", "missing-evidence");

        Decision result = new Pass();
        var hasError = false;
        foreach (var finding in evidence.Diagnostics)
        {
            result = Stronger(result, Classify(finding, spec.Unresolved));
            hasError |= finding is { Severity: "error" };
        }

        // A compiler/analyzer error may stop later projects from being observed.
        // Only an explicit error can explain a partial inventory.
        var stopped = result is Block && hasError;
        var refs = evidence.References;
        var uses = evidence.Uses;
        if (Cycle(refs)) result = Stronger(result, new Block("projectReferences", "AR002"));
        result = Stronger(result, Compare("Core", spec.Core, refs.Core, uses.Core, stopped));
        result = Stronger(result, Compare("Infrastructure", spec.Infrastructure, refs.Infrastructure, uses.Infrastructure, stopped));
        return Stronger(result, Compare("Shell", spec.Shell, refs.Shell, uses.Shell, stopped));
    }

    // A three-vertex graph can only have cycles of length one, two or three.
    private static bool Cycle(Graph graph)
    {
        var core = graph.Core ?? Edges.None;
        var infra = graph.Infrastructure ?? Edges.None;
        var shell = graph.Shell ?? Edges.None;
        bool To(Edges from, Edges dest) => (from & dest) != 0;
        return To(core, Edges.Core) || To(infra, Edges.Infrastructure) || To(shell, Edges.Shell)
            || To(core, Edges.Infrastructure) && To(infra, Edges.Core)
            || To(core, Edges.Shell) && To(shell, Edges.Core)
            || To(infra, Edges.Shell) && To(shell, Edges.Infrastructure)
            || To(core, Edges.Infrastructure) && To(infra, Edges.Shell) && To(shell, Edges.Core)
            || To(core, Edges.Shell) && To(shell, Edges.Infrastructure) && To(infra, Edges.Core);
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

    private static Decision Compare(string layer, Project project, Edges? references, Edges? uses, bool stopped)
    {
        if (references is null || uses is null)
        {
            if (stopped) return new Pass();
            return new CheckFailed(layer, "missing-observation");
        }
        if ((references.Value & ~project.Allowed) != 0) return new Block(layer, "AR004");
        if ((uses.Value & ~project.Allowed) != 0) return new Block(layer, "AR001");
        if (uses.Value != project.Expected) return new Block(layer, "AR005");
        return new Pass();
    }
}
