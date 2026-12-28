namespace ArchitectureDrift;

public enum Operation { Read, Publish }
public sealed record Right(Operation Operation, string Service, string Resource);
public sealed record Probe(Right Right, bool Allowed);
public sealed record Flow(string Owner, string Key, string Queue, string Handler);
public sealed record Route(string Key, string Queue);
public sealed record Issue(string Code, string Subject);
public sealed record Inspection(Issue[] Violations, Issue[] Gaps, bool Invalid = false);
public sealed record Delta(string Verdict, Issue[] Introduced, Issue[] Persistent, Issue[] Resolved,
    Issue[] Unverified, Issue[] Gaps);

public static class Drift
{
    // A service can publish the keys it owns and read the queues it handles.
    // Derive both positive and negative checks from the same bounded contract.
    public static Probe[] Expected(Flow[] flows)
    {
        var services = flows.Select(f => f.Owner).Concat(flows.Select(f => f.Handler)).Distinct().ToArray();
        var rights = services.SelectMany(s => Rights(s, flows));
        return rights.Distinct().Select(r => new Probe(r, r.Operation == Operation.Read
            ? flows.Any(f => f.Handler == r.Service && f.Queue == r.Resource)
            : flows.Any(f => f.Owner == r.Service && f.Key == r.Resource))).ToArray();
    }

    private static Right[] Rights(string service, Flow[] flows) =>
        flows.Select(f => new Right(Operation.Read, service, f.Queue))
            .Concat(flows.Select(f => new Right(Operation.Publish, service, f.Key))).ToArray();

    // Join independently witnessed capabilities, never handler receipts. Each path
    // is possible in this finite matrix. It says nothing about whether it was used.
    public static Flow[] Exposures(Flow[] approved, Route[] routes, Probe[] probes)
    {
        var writes = probes.Where(p => p.Allowed && p.Right.Operation == Operation.Publish)
            .Select(p => p.Right).ToArray();
        var reads = probes.Where(p => p.Allowed && p.Right.Operation == Operation.Read)
            .Select(p => p.Right).ToArray();
        return writes.SelectMany(w => Destinations(w, routes, reads))
            .Where(f => !approved.Any(a => a == f)).Distinct()
            .OrderBy(f => f.Owner, StringComparer.Ordinal).ThenBy(f => f.Key, StringComparer.Ordinal)
            .ThenBy(f => f.Queue, StringComparer.Ordinal).ThenBy(f => f.Handler, StringComparer.Ordinal).ToArray();
    }

    private static Flow[] Destinations(Right write, Route[] routes, Right[] reads) =>
        reads.Where(r => routes.Any(route => route.Key == write.Resource && route.Queue == r.Resource))
            .Select(r => new Flow(write.Service, write.Resource, r.Resource, r.Service)).ToArray();

    // Topology observations come from the existing MQ06 checker. A missing ACL measurement
    // supplies neither a denial nor evidence that an earlier grant has been removed.
    public static Inspection Inspect(Flow[] flows, Issue[] topology, bool cycle, Probe[] actual)
    {
        var expected = Expected(flows);
        if (expected.Length == 0 || actual.Select(p => p.Right).Distinct().Count() != actual.Length ||
            actual.Any(p => !expected.Any(e => e.Right == p.Right)))
            return new([], [new("InvalidProbeSet", "permissions")], true);

        var changed = expected.Where(e => actual.Any(p => e.Right == p.Right && p.Allowed != e.Allowed))
            .Select(e => new Issue(e.Allowed ? "Denied" : "ExtraGrant", Subject(e.Right)));
        var missing = expected.Where(e => !actual.Any(p => p.Right == e.Right))
            .Select(e => new Issue("Unmeasured", Subject(e.Right)));
        var gaps = topology.Where(i => i.Code == "NotObserved").Concat(missing).ToArray();
        return new(Ordered(topology.Where(i => i.Code != "NotObserved").Concat(changed).ToArray()),
            Ordered(cycle ? gaps.Append(new Issue("Cycle", "observed")).ToArray() : gaps));
    }

    // A baseline records what was seen. It grants no exemption from the contract.
    public static Delta Compare(Inspection previous, Inspection current)
    {
        var before = previous.Violations;
        var now = current.Violations;
        if (previous.Invalid || current.Invalid)
            return new("CheckFailed", [], [], [], [], Ordered(previous.Gaps.Concat(current.Gaps).ToArray()));
        // MQ06 reports silence only for declared events. An undeclared event that stops appearing was not
        // observed either, so its findings stay open. Its first appearance still counts as introduced.
        var silent = before.Where(i => i.Code == "UnknownEvent" && !now.Any(v => v == i))
            .Select(i => new Issue("NotObserved", i.Subject));
        var candidate = current with { Gaps = current.Gaps.Concat(silent).ToArray() };
        var introduced = now.Where(i => !before.Any(v => v == i) && Covered(previous, i)).ToArray();
        var persistent = now.Where(i => before.Any(v => v == i)).ToArray();
        var resolved = before.Where(i => !now.Any(v => v == i) && Covered(candidate, i)).ToArray();
        var uncertain = before.Where(i => !now.Any(v => v == i) && !Covered(candidate, i))
            .Concat(now.Where(i => !before.Any(v => v == i) && !Covered(previous, i))).ToArray();
        // A past cycle is a graph observation, not a hole in the baseline.
        var gaps = previous.Gaps.Where(i => i.Code != "Cycle")
            .Select(i => i with { Code = "Base" + i.Code }).Concat(candidate.Gaps).ToArray();
        var verdict = now.Length > 0 ? "Block" : gaps.Length > 0 ? "Review" : "Pass";
        return new(verdict, Ordered(introduced), Ordered(persistent), Ordered(resolved), Ordered(uncertain), Ordered(gaps));
    }

    private static bool Covered(Inspection snapshot, Issue violation) => violation.Code switch
    {
        "ExtraGrant" or "Denied" => !snapshot.Gaps.Any(g => g.Code == "Unmeasured" && g.Subject == violation.Subject),
        "MissingBinding" or "ExtraBinding" or "UnapprovedRoute" => true,
        _ => !snapshot.Gaps.Any(g => g.Code == "NotObserved" &&
            (violation.Subject == g.Subject || violation.Subject.StartsWith(g.Subject + "/", StringComparison.Ordinal)))
    };

    private static string Subject(Right right) =>
        (right.Operation == Operation.Read ? "read/" : "publish/") + right.Service + "/" + right.Resource;

    private static Issue[] Ordered(Issue[] items) => items.Distinct()
        .OrderBy(i => i.Code, StringComparer.Ordinal).ThenBy(i => i.Subject, StringComparer.Ordinal).ToArray();
}
