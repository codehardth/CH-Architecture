using System.Text;
using System.Text.Json;

public static class Evidence
{
    public static async Task Verify(Probe[] probes, Probe[] followups, Storage parked, Storage final,
        Dictionary<Guid, bool> letters, Dictionary<string, Counters> before, Dictionary<string, Counters> after,
        Dictionary<string, Counters> recovery, bool write)
    {
        var all = probes.Concat(followups).ToArray();
        var known = all.Select(p => p.Id).ToHashSet();
        if (parked.Effects.Count != 0 || parked.Letters.Count != 0 ||
            parked.Inbox.Keys.Except(probes.Select(p => p.Id)).Any() ||
            final.Inbox.Keys.Concat(final.Effects.Keys).Concat(final.Letters.Keys).Except(known).Any())
            throw new InvalidOperationException("Premature effects or unattributed storage rows");

        var report = new StringBuilder("""
            # POC-MQ05 · Observed results

            [Experiment](../README.md) · [Observed counters and database state](evidence.json)

            Each row reached Wolverine once. The redelivery case starts with a separate AMQP get and requeue.
            Calls include the initial attempt. The first checkpoint holds the handler before it writes or throws.
            Follow-ups use the previous queue's terminal counters as their baseline.
            "RabbitMQ" is the rejected delivery with `x-death`. "RabbitMQ copy" is published by Wolverine without it.

            | # | Scenario | Mode | ACK while held | Inbox while held | Calls | Redelivered | Final ACK | Final inbox | Effect | Dead letter | Verdict |
            |---|---|---|---:|---|---:|---:|---:|---|---:|---|---|

            """);
        var snapshots = new List<object>();
        var controls = 0;
        foreach (var p in all)
        {
            var followup = p.Index > probes.Length;
            var end = after[p.Queue];
            if (followup)
            {
                var next = recovery[p.Queue];
                end = new Counters(next.Deliveries - end.Deliveries, next.Acks - end.Acks,
                    next.Unacked, next.Ready, next.Redelivered - end.Redelivered);
            }
            var reserved = final.Effects.TryGetValue(p.Id, out var units);
            if (reserved && units != p.Index) throw new InvalidOperationException("Incorrect reservation");
            var stored = final.Letters.GetValueOrDefault(p.Id);
            if (stored != null && stored != ExpectedException(p.Case.Fault))
                throw new InvalidOperationException($"Unexpected dead letter cause {stored} for {p.Case.Name}");
            var facts = new Facts(followup ? null : before[p.Queue], parked.Inbox.GetValueOrDefault(p.Id),
                end, p.Received, p.Calls, p.Failures, reserved, final.Inbox.GetValueOrDefault(p.Id),
                letters.TryGetValue(p.Id, out var rejected) && rejected,
                letters.ContainsKey(p.Id) && !rejected, stored);
            var violation = Policy.Evaluate(p.Case, facts, followup);
            if (violation != p.Case.Control)
                throw new InvalidOperationException($"{p.Case.Name} expected {p.Case.Control}, observed {violation}");
            if (violation != Violation.None) controls++;
            var verdict = violation == Violation.None ? "Pass" : $"Control · {violation}";
            var destination = facts.BrokerRejected ? "RabbitMQ" : facts.BrokerCopied ? "RabbitMQ copy" : stored != null ? "PostgreSQL" : "—";
            var source = probes.Single(source => source.Queue == p.Queue).Index;
            snapshots.Add(new
            {
                p.Index, p.Case.Name, Listener = p.Case.Mode.ToString(), SourceQueue = source,
                Followup = followup, Observation = facts, Verdict = verdict
            });
            report.AppendLine($"| {p.Index} | {p.Case.Name} | {p.Case.Mode} | {facts.Parked?.Acks.ToString() ?? "—"} | {facts.ParkedInbox ?? "—"} | {p.Calls} | {end.Redelivered} | {end.Acks} | {facts.FinalInbox ?? "—"} | {(reserved ? 1 : 0)} | {destination} | {verdict} |");
        }
        if (controls != 7 || probes.Length != 18 || followups.Length != 2)
            throw new InvalidOperationException("Incomplete scenario matrix");
        var json = JsonSerializer.Serialize(snapshots, new JsonSerializerOptions { WriteIndented = true });
        await Compare("results/evidence.json", json + "\n", write);
        await Compare("results/outcomes.md", report.ToString(), write);
        Console.WriteLine($"Verified {all.Length} scenarios, including {controls} negative controls and {followups.Length} healthy follow-ups.");
    }

    public static string ExpectedException(Failure fault) => fault switch
    {
        Failure.Transient => nameof(Transient),
        Failure.Permanent => nameof(Permanent),
        Failure.RetryPermanent => nameof(Misclassified),
        Failure.TooFew => nameof(ShortBudget),
        _ => throw new InvalidOperationException("Unexpected dead letter cause")
    };

    private static async Task Compare(string path, string actual, bool write)
    {
        actual = actual.ReplaceLineEndings("\n");
        if (write)
        {
            Directory.CreateDirectory("results");
            await File.WriteAllTextAsync(path, actual);
        }
        else if ((await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n") != actual)
            throw new InvalidOperationException($"Evidence drift in {path}. Review before refreshing.");
    }
}
