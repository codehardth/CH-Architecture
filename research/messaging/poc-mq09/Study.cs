using ArchitectureDrift;

public sealed record Observation(string TopologyVerdict, Inspection Inspection, Flow[] Possible);
public sealed record Outcome(string Name, Revision Before, Revision After, string TopologyVerdict,
    Delta Drift, Flow[] Possible);
public sealed record Evidence(Contract[] Contract, Samples Samples, Outcome[] Outcomes);

public static class Study
{
    public static Evidence Run(Samples samples)
    {
        var original = JsonWire.Write(samples);
        var rules = Fixtures.Contract();
        var flows = rules.SelectMany(c => c.Subscribers.Select(s => new Flow(c.Owner, c.Key, s.Queue, s.Service))).ToArray();
        var trials = Fixtures.Traces();
        if (samples.Traces.Length != trials.Length ||
            !samples.Access.Select(a => a.Name).SequenceEqual(AccessLab.Profiles) ||
            samples.Access.Any(a => a.Probes.Length != 12))
            throw new InvalidDataException("Incomplete scenario or permission inventory");

        var snapshots = samples.Traces.Select((t, i) => (t.Name, Observed: Projection.RoundTrip(t, i, trials[i])))
            .ToDictionary(t => t.Name, t => t.Observed);
        Observation Inspect(Revision revision)
        {
            var snapshot = snapshots[revision.Trace];
            var policy = Policy.Evaluate(rules, snapshot);
            var findings = policy.Findings.Select(f => new Issue(f.Code, f.Subject)).ToArray();
            var routes = snapshot.Bindings.SelectMany(b => rules.Where(c => Topic.Matches(b.Pattern, c.Key))
                .Select(c => new Route(c.Key, b.Queue))).ToArray();
            var probes = samples.Access.Single(a => a.Name == revision.Access).Probes;
            if (revision.OmitRead) probes = probes.Where(p => p.Right != Controls.AnalyticsRead).ToArray();
            var inspection = Drift.Inspect(flows, findings, policy.Cycles.Length > 0, probes);
            var paths = Drift.Exposures(flows, routes, probes);
            if (JsonWire.Write(inspection) != JsonWire.Write(Drift.Inspect(flows.Reverse().ToArray(),
                    findings.Reverse().ToArray(), policy.Cycles.Length > 0, probes.Reverse().ToArray())) ||
                !paths.SequenceEqual(Drift.Exposures(flows, [.. routes.Reverse(), .. routes], probes.Reverse().ToArray())))
                throw new InvalidOperationException("Unstable projection");
            return new(policy.Verdict, inspection, paths);
        }

        var rows = Comparisons.All().Select(c =>
        {
            var before = Inspect(c.Before);
            var now = Inspect(c.After);
            var delta = Drift.Compare(before.Inspection, now.Inspection);
            Comparisons.Verify(c, delta, now.Possible);
            return new Outcome(c.Name, c.Before, c.After, now.TopologyVerdict, delta, now.Possible);
        }).ToArray();
        if (rows.Length != 34 || rows.Select(r => r.Name).Distinct().Count() != rows.Length)
            throw new InvalidOperationException("Comparison matrix changed");
        Controls.Verify(flows, samples);
        if (original != JsonWire.Write(samples)) throw new InvalidOperationException("Input mutation");
        return new(rules, samples, rows);
    }
}
