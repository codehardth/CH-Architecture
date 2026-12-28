using Npgsql;
using System.Text;
using System.Text.Json;

public static class Evidence
{
    public static async Task Verify(NpgsqlDataSource db, Probe[] probes, bool write)
    {
        var snapshots = new List<object>();
        var report = new StringBuilder("""
            # POC-MQ04 · Observed results

            [Experiment](../README.md) · [Committed rows](evidence.json)

            All rows use a Wolverine durable inbox. A control must expose exactly the listed violation.
            Effects count committed reservations. Calls include retries.

            | # | Scenario | Guard | Publishes | Received | IDs | Calls | Effects | Receipts | Conflicts | Verdict |
            |---|---|---|---:|---:|---:|---:|---:|---:|---:|---|

            """);

        var effects = await ReadRows(db, "effects");
        var receipts = await ReadRows(db, "receipts");
        if (effects.Keys.Concat(receipts.Keys).Except(probes.Select(p => p.Number)).Any())
            throw new InvalidOperationException("Unattributed database rows");

        await using (var dead = db.CreateCommand("SELECT count(*) FROM wolverine_dead_letters"))
            if ((long)(await dead.ExecuteScalarAsync())! != 0) throw new InvalidOperationException("Unexpected dead letters");

        var controls = 0;
        foreach (var probe in probes)
        {
            var test = probe.Case;
            var ids = test.Deliveries.Select(d => d.Id).Distinct().ToArray();
            var committed = effects.GetValueOrDefault(probe.Number, []);
            var claimed = receipts.GetValueOrDefault(probe.Number, []);
            var label = $"{probe.Number}. {test.Guard} / {test.Name}";
            // Without this check a replay that never arrived would look like one stopped at the inbox.
            if (probe.Received != test.Deliveries.Length || probe.Calls != test.Calls || probe.Faults != (test.Fault == Fault.None ? 0 : 1)
                || probe.Arrivals.Count != (test.Race ? 2 : 0)
                || (test.InFlight && !probe.InTransaction.Task.IsCompletedSuccessfully))
                throw new InvalidOperationException($"Unexpected execution path for {label}");
            if (!Policy.SameRows(test.Guard == Guard.Receipt ? test.Expected : [], claimed))
                throw new InvalidOperationException($"Unexpected receipts for {label}");

            var violation = Policy.Evaluate(test, committed, probe.Conflicts);
            if (violation != test.Control)
                throw new InvalidOperationException($"{label} expected {test.Control}, observed {violation}");
            if (violation != Violation.None) controls++;
            var verdict = violation == Violation.None ? "Pass" : $"Control · {violation}";

            report.AppendLine($"| {probe.Number} | {test.Name} | {test.Guard} | {test.Deliveries.Length} | {probe.Received} | {ids.Length} | {probe.Calls} | {committed.Length} | {claimed.Length} | {probe.Conflicts} | {verdict} |");
            snapshots.Add(new
            {
                probe.Number, test.Name, Guard = test.Guard.ToString(), Verdict = verdict,
                // Map random wire IDs to stable ordinals, preserving repeats.
                Deliveries = test.Deliveries.Select(d => new { Id = Array.IndexOf(ids, d.Id) + 1, d.Request }),
                probe.Received, probe.Calls, probe.Faults, Participants = probe.Arrivals.Count, test.InFlight,
                probe.Conflicts, Effects = committed, Receipts = claimed
            });
        }
        if (controls == 0 || controls == probes.Length) throw new InvalidOperationException("Incomplete matrix");
        var json = JsonSerializer.Serialize(snapshots, new JsonSerializerOptions { WriteIndented = true });
        await Compare("results/evidence.json", json + "\n", write);
        await Compare("results/outcomes.md", report.ToString(), write);
        Console.WriteLine($"Verified {probes.Length} scenarios including {controls} detected negative controls.");
    }

    private static async Task<Dictionary<int, Reservation[]>> ReadRows(NpgsqlDataSource db, string table)
    {
        var rows = new List<(int Probe, Reservation Request)>();
        await using var cmd = db.CreateCommand($"SELECT probe, consumer, tenant, operation, units FROM {table}");
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add((reader.GetInt32(0), new Reservation(reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetInt32(4))));
        return rows.GroupBy(x => x.Probe).ToDictionary(g => g.Key, g => Policy.Sort(g.Select(x => x.Request)));
    }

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
