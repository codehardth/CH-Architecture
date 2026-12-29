namespace Architecture.Policy;

// All labels refer to cases, including those where the analyzer emitted nothing.
// A missed block and a false alert are disjoint subsets of the non-exact cases.
public sealed record ReviewedCases(int Reviewed, int Clean, int RequiredBlocks, int Exact,
    int FalsePositives, int MissedViolations);
public sealed record ScanCost(string Runner, int Samples, int MedianMs, decimal MedianPeakMiB);
public sealed record MetricChange(int? Exact, int? FalsePositives, int? MissedViolations,
    int? Unresolved, int? MedianMs, decimal? MedianPeakMiB);

public static partial class Engine
{
    public static bool Consistent(ReviewedCases c) =>
        c.Reviewed > 0 && c.Clean >= 0 && c.RequiredBlocks >= 0 && c.Clean <= c.Reviewed - c.RequiredBlocks &&
        c.FalsePositives >= 0 && c.FalsePositives <= c.Clean &&
        c.MissedViolations >= 0 && c.MissedViolations <= c.RequiredBlocks &&
        c.Exact >= c.Clean - c.FalsePositives && c.Exact <= c.Reviewed - c.FalsePositives - c.MissedViolations;

    // The collector pins fixture, revision and policy per series. A different set
    // of reviewed cases or a different runner cannot establish a comparable delta.
    public static MetricChange CompareAccuracy(ReviewedCases? first, ReviewedCases? next,
        int? firstUnresolved, int? nextUnresolved, ScanCost? before, ScanCost? after)
    {
        var labels = first != null && next != null && first.Reviewed == next.Reviewed &&
            first.Clean == next.Clean && first.RequiredBlocks == next.RequiredBlocks;
        var cost = before != null && after != null && before.Runner == after.Runner;
        return new(labels ? next!.Exact - first!.Exact : null,
            labels && first!.Clean > 0 ? next!.FalsePositives - first.FalsePositives : null,
            labels && first!.RequiredBlocks > 0 ? next!.MissedViolations - first.MissedViolations : null,
            nextUnresolved - firstUnresolved,
            cost ? after!.MedianMs - before!.MedianMs : null,
            cost ? after!.MedianPeakMiB - before!.MedianPeakMiB : null);
    }
}
