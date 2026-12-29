using Architecture.Policy;

namespace ChArch;

internal sealed record BenchmarkManifest(string Schema, Benchmark[] Accuracy, Pilot? Pilot = null);
// People decide. The tool records the decision beside the evidence and never derives it from the numbers.
internal sealed record Pilot(string Decision, string Reason)
{
    public static readonly string[] Decisions = ["undecided", "adopt", "extend", "stop"];
}
internal sealed record Benchmark(string Fixture, string Revision, string Policy, Measurement[] Runs);
internal sealed record Measurement(string Analyzer, ReviewedCases? Labels = null, int? Unresolved = null,
    ScanCost? Performance = null, string? Unavailable = null);

internal sealed record AccuracyReport(Series[] Accuracy,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Pilot? Pilot = null)
{
    public string Schema => "ch.architecture.accuracy-report/1";
}

internal sealed record Series(string Fixture, string Revision, string Policy, Observation[] Runs);
internal sealed record Observation(string Analyzer, ReviewedCases? Labels, int? Unresolved, ScanCost? Performance,
    string? Unavailable, string[] Missing, MetricChange? Change);

internal static class Accuracy
{
    public static Pilot? Check(Pilot? pilot) => pilot == null ||
        Pilot.Decisions.Contains(pilot.Decision) && Dashboard.Label(pilot.Reason) ? pilot
        : throw new InvalidDataException("Expected a pilot decision of " + string.Join(", ", Pilot.Decisions) + " and a reason.");

    public static Series[] Compare(Benchmark[] groups)
    {
        if (groups is not { Length: > 0 and <= 200 })
            throw new InvalidDataException("Expected 1 to 200 accuracy groups.");
        var keys = new HashSet<(string, string, string)>();
        var remaining = 1000;
        var result = new List<Series>();
        foreach (var group in groups)
        {
            if (group == null || !Dashboard.Label(group.Fixture) || !Dashboard.Label(group.Revision) ||
                !Dashboard.Label(group.Policy) || !keys.Add((group.Fixture, group.Revision, group.Policy)) ||
                group.Runs is not { Length: > 0 } || group.Runs.Length > remaining)
                throw new InvalidDataException("Use unique fixture, revision and policy groups with up to 1000 runs in total.");
            remaining -= group.Runs.Length;
            var versions = new HashSet<string>(StringComparer.Ordinal);
            var rows = new List<Observation>();
            var first = group.Runs[0];
            foreach (var run in group.Runs)
            {
                if (run == null || !Dashboard.Label(run.Analyzer) || !versions.Add(run.Analyzer) ||
                    run.Labels != null && !Engine.Consistent(run.Labels) || run.Unresolved < 0 ||
                    run.Performance is { } p && (!Dashboard.Label(p.Runner) || p.Samples <= 0 ||
                        p.MedianMs < 0 || p.MedianPeakMiB < 0))
                    throw new InvalidDataException("Invalid accuracy measurement or duplicate analyzer in " + group.Fixture);

                var missing = new List<string>();
                if (run.Labels == null) missing.Add("labels");
                if (run.Unresolved == null) missing.Add("unresolved");
                if (run.Performance == null) missing.Add("performance");
                if (missing.Count == 3 ? !Dashboard.Label(run.Unavailable) : run.Unavailable != null)
                    throw new InvalidDataException("Supply measurements or an unavailable reason for " + run.Analyzer);

                var delta = rows.Count == 0 ? null : Engine.CompareAccuracy(first.Labels, run.Labels,
                    first.Unresolved, run.Unresolved, first.Performance, run.Performance);
                rows.Add(new(run.Analyzer, run.Labels, run.Unresolved, run.Performance, run.Unavailable,
                    [.. missing], delta));
            }
            result.Add(new(group.Fixture, group.Revision, group.Policy, [.. rows]));
        }
        return [.. result];
    }
}
