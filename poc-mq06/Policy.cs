public sealed record Subscription(string Queue, string Service, string Pattern);
public sealed record Contract(string Event, string Owner, string Key, params Subscription[] Subscribers);
public sealed record Binding(string Queue, string Pattern);
public sealed record Publisher(int Number, string Event, string Service, string Key);
public sealed record Receipt(int Number, string Queue, string? Service);
public sealed record Snapshot(Publisher[] Publications, Binding[] Bindings, Receipt[] Receipts);
public sealed record Finding(string Code, string Subject);
public sealed record Edge(string From, string Event, string To);
public sealed record Decision(string Verdict, Finding[] Findings, Edge[] Graph, string[][] Cycles);

public static class Policy
{
    public static Decision Evaluate(Contract[] declared, Snapshot observed)
    {
        var contracts = declared.ToDictionary(c => c.Event, StringComparer.Ordinal);
        var issues = new HashSet<Finding>();
        var graph = new HashSet<Edge>();
        var approved = declared.SelectMany(c => c.Subscribers)
            .Select(s => new Binding(s.Queue, s.Pattern)).ToHashSet();
        foreach (var b in approved.Except(observed.Bindings))
            issues.Add(new("MissingBinding", $"{b.Queue}/{b.Pattern}"));
        foreach (var b in observed.Bindings.Except(approved))
            issues.Add(new("ExtraBinding", $"{b.Queue}/{b.Pattern}"));

        // An approved pattern can also reach events that other contracts keep away from that queue.
        // Declared keys reveal this before any such event is published. Extra bindings already block.
        foreach (var b in observed.Bindings.Where(approved.Contains))
            foreach (var c in declared)
                if (Topic.Matches(b.Pattern, c.Key) && c.Subscribers.All(s => s.Queue != b.Queue))
                    issues.Add(new("UnapprovedRoute", $"{c.Event}/{b.Queue}/{b.Pattern}"));

        foreach (var contract in declared)
        {
            var sources = observed.Publications.Where(x => x.Event == contract.Event)
                .Select(x => x.Service).Distinct(StringComparer.Ordinal).ToArray();
            if (sources.Length == 0) issues.Add(new("NotObserved", contract.Event));
            if (sources.Length > 1) issues.Add(new("MultiplePublishers", contract.Event));
        }

        foreach (var message in observed.Publications)
        {
            var received = observed.Receipts.Where(x => x.Number == message.Number).ToArray();
            var actual = new HashSet<(string Queue, string Service)>();
            foreach (var r in received)
            {
                if (r.Service == null)
                {
                    issues.Add(new("NoListener", $"{message.Event}/{r.Queue}"));
                    continue;
                }
                actual.Add((r.Queue, r.Service));
                graph.Add(new(message.Service, message.Event, r.Service));
            }

            if (!contracts.TryGetValue(message.Event, out var rule))
            {
                issues.Add(new("UnknownEvent", message.Event));
                continue;
            }
            if (message.Service != rule.Owner)
                issues.Add(new("WrongPublisher", $"{message.Event}/{message.Service}"));
            if (message.Key != rule.Key)
                issues.Add(new("WrongKey", $"{message.Event}/{message.Key}"));

            var expected = rule.Subscribers.Select(s => (s.Queue, s.Service)).ToHashSet();
            foreach (var receiver in expected.Except(actual))
                issues.Add(new("MissingReceiver", $"{message.Event}/{receiver.Queue}/{receiver.Service}"));
            foreach (var receiver in actual.Except(expected))
                issues.Add(new("ExtraReceiver", $"{message.Event}/{receiver.Queue}/{receiver.Service}"));
        }

        var findings = issues.OrderBy(x => x.Code, StringComparer.Ordinal)
            .ThenBy(x => x.Subject, StringComparer.Ordinal).ToArray();
        var edges = graph.OrderBy(x => x.From, StringComparer.Ordinal)
            .ThenBy(x => x.Event, StringComparer.Ordinal).ThenBy(x => x.To, StringComparer.Ordinal).ToArray();
        var cycles = CyclicComponents(edges);
        var verdict = findings.Any(x => x.Code != "NotObserved") ? "Block"
            : cycles.Length > 0 || findings.Length > 0 ? "Review" : "Pass";
        return new Decision(verdict, findings, edges, cycles);
    }

    // Transitive closure on the small observed service graph. A path back to itself
    // is required even for a singleton. Downstream-only services are not cycle members.
    private static string[][] CyclicComponents(Edge[] edges)
    {
        var nodes = edges.SelectMany(e => new[] { e.From, e.To }).Distinct().Order(StringComparer.Ordinal).ToArray();
        var reachable = edges.Select(e => (e.From, e.To)).ToHashSet();
        foreach (var via in nodes)
            foreach (var from in nodes)
                if (reachable.Contains((from, via)))
                    foreach (var to in nodes)
                        if (reachable.Contains((via, to))) reachable.Add((from, to));

        var seen = new HashSet<string>();
        var groups = new List<string[]>();
        foreach (var node in nodes)
        {
            if (seen.Contains(node) || !reachable.Contains((node, node))) continue;
            var group = nodes.Where(other => reachable.Contains((node, other)) &&
                reachable.Contains((other, node))).ToArray();
            seen.UnionWith(group);
            groups.Add(group);
        }
        return groups.ToArray();
    }
}
