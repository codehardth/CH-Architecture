using System.Text;
using System.Text.Json;

public sealed record Result(string Name, Contract[] Contracts, Snapshot Observation, Decision Decision);

public static class Evidence
{
    // Only reuse observations. Current contracts, policy decisions and expected outcomes
    // are computed independently of the corresponding fields in the saved report.
    public static async Task Replay()
    {
        var saved = JsonSerializer.Deserialize<Result[]>(await File.ReadAllTextAsync("results/evidence.json"));
        var cases = Cases.All();
        if (saved == null || saved.Length != cases.Length)
            throw new InvalidOperationException("Missing or extra snapshots");
        var results = cases.Select((test, i) => Evaluate(test, saved[i].Observation)).ToList();
        await Report(results, write: false);
    }

    public static Result Evaluate(Case scenario, Snapshot snapshot)
    {
        var publications = scenario.Send.Select((s, i) => new Publisher(i + 1, s.Event, s.Service, s.Key));
        if (!publications.SequenceEqual(snapshot.Publications) ||
            scenario.Install.Length != snapshot.Bindings.Length ||
            !scenario.Install.ToHashSet().SetEquals(snapshot.Bindings))
            throw new InvalidOperationException($"Fixture diverged from the test inputs for {scenario.Name}");
        CheckCoverage(snapshot);
        var decision = Policy.Evaluate(scenario.Rules, snapshot);
        AssertExpected(scenario, decision);
        return new Result(scenario.Name, scenario.Rules, snapshot, decision);
    }

    // Confirm every matching destination independently of the declared business rules.
    // RabbitMQ delivers a single copy per queue even when several bindings match.
    private static void CheckCoverage(Snapshot snapshot)
    {
        if (snapshot.Publications.Length == 0) throw new InvalidOperationException("No publication evidence");
        var expected = snapshot.Publications.SelectMany(p => snapshot.Bindings
            .Where(b => Matches(b.Pattern, p.Key)).Select(b => (p.Number, b.Queue))).ToHashSet();
        if (snapshot.Receipts.Length != expected.Count ||
            !expected.SetEquals(snapshot.Receipts.Select(r => (r.Number, r.Queue))))
            throw new InvalidOperationException("Observed routing and message receipts disagree");
    }

    // Topic words are case-sensitive. A star consumes one word and a hash consumes zero or more.
    private static bool Matches(string pattern, string key)
    {
        var words = key.Split('.');
        var match = new bool[words.Length + 1];
        match[0] = true;
        foreach (var token in pattern.Split('.'))
        {
            if (token == "#")
            {
                for (var i = 1; i <= words.Length; i++) match[i] |= match[i - 1];
            }
            else
            {
                for (var i = words.Length; i > 0; i--)
                    match[i] = match[i - 1] && (token == "*" || token == words[i - 1]);
                match[0] = false;
            }
        }
        return match[^1];
    }

    private static void AssertExpected(Case scenario, Decision actual)
    {
        var findings = actual.Findings.Select(f => $"{f.Code} {f.Subject}").ToArray();
        var groups = actual.Cycles.Select(nodes => string.Join("+", nodes)).ToArray();
        if (actual.Verdict != scenario.Verdict || !findings.SequenceEqual(scenario.Findings) ||
            !groups.SequenceEqual(scenario.Components ?? []))
            throw new InvalidOperationException($"{scenario.Name} produced {actual.Verdict} {string.Join(", ", findings)} {string.Join(", ", groups)}");
    }

    public static async Task Report(List<Result> rows, bool write)
    {
        var passed = rows.Count(r => r.Decision.Verdict == "Pass");
        var blocked = rows.Count(r => r.Decision.Verdict == "Block");
        var review = rows.Count(r => r.Decision.Verdict == "Review");
        if (passed != 7 || blocked != 12 || review != 3 || rows.Count != passed + blocked + review)
            throw new InvalidOperationException("Incomplete ownership matrix");

        var report = new StringBuilder("""
            # POC-MQ06 · Observed results

            [Experiment](../README.md) · [Rules, broker snapshots, receipts and service graphs](evidence.json)

            Every verdict, finding and group of cycle members matched its expected value.
            Deliveries count handler calls. Retained messages were read from a queue with zero consumers.
            Cycle members are sorted by name and do not imply traversal order.

            | # | Case | Published | Delivered | Retained | Decision | Findings | Cycle members |
            |---|---|---:|---:|---:|---|---|---|

            """);
        var index = 0;
        foreach (var row in rows)
        {
            var snapshot = row.Observation;
            var decision = row.Decision;
            var retained = snapshot.Receipts.Count(x => x.Service == null);
            var findings = decision.Findings.Select(f => $"`{f.Code} {f.Subject}`");
            var cycles = decision.Cycles.Select(c => string.Join(", ", c));
            report.AppendLine($"| {++index} | {row.Name} | {snapshot.Publications.Length} | {snapshot.Receipts.Length - retained} | {retained} | {decision.Verdict} | {string.Join(" · ", findings.DefaultIfEmpty("—"))} | {string.Join(" · ", cycles.DefaultIfEmpty("—"))} |");
        }

        var json = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
        await Compare("results/evidence.json", json + "\n", write);
        await Compare("results/outcomes.md", report.ToString(), write);
        Console.WriteLine($"Verified {rows.Count} scenarios. Pass {passed}, Block {blocked}, Review {review}.");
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
