using Recovery;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record Row(Scenario Scenario, Sample Sample, Assessment Assessment);

public static class Evidence
{
    private const string FileName = "results/evidence.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public static Sample[] Replay()
    {
        var rows = JsonSerializer.Deserialize<Row[]>(File.ReadAllText(FileName), Json)
            ?? throw new InvalidDataException("Empty evidence");
        // Rebuild scenarios and verdicts independently. Compare the entire document below.
        return rows.Select(row => row.Sample).ToArray();
    }

    public static void Verify(Scenario[] cases, Sample[] samples, bool write)
    {
        if (samples.Length != 21 || cases.Length != samples.Length) throw new InvalidDataException("Missing trials");
        var rows = cases.Select((test, i) =>
        {
            var sample = samples[i];
            var result = RecoveryPolicy.Evaluate(sample);
            Checks.Verify(test, sample, result);
            return new Row(test, sample, result);
        }).ToArray();
        var controls = Checks.Controls(samples[2], samples[9], samples[19]);
        var passed = rows.Count(r => r.Assessment.Verdict == Verdict.Pass);
        var blocked = rows.Count(r => r.Assessment.Verdict == Verdict.Block);
        if (passed != 5 || blocked != 16) throw new InvalidOperationException("Unexpected matrix");
        var summary = $"Verified {rows.Length} cases. Pass {passed}, Block {blocked}.";
        var report = new StringBuilder();
        report.AppendLine("# POC-MQ10 · Recovery results");
        report.AppendLine();
        report.AppendLine("[Experiment](../README.md) · [Measurements](evidence.json) · [Expected outcomes](../Checks.cs)");
        report.AppendLine();
        report.AppendLine(summary);
        report.AppendLine($"All verdicts, findings, checkpoint counts and {controls} policy controls matched expectations.");
        report.AppendLine();
        report.AppendLine("## Work in transit");
        report.AppendLine();
        report.AppendLine("| Checkpoint | Observed |");
        report.AppendLine("|---|---:|");
        report.AppendLine($"| Handlers parked before the process was killed | {rows.Length} |");
        report.AppendLine($"| Consumer ACKs before the kill | {samples.Sum(s => s.Parked.Acknowledged)} |");
        report.AppendLine($"| PostgreSQL inbox rows still Incoming | {samples.Count(s => s.AtKill.Inbox == "Incoming")} |");
        report.AppendLine($"| Returned to RabbitMQ after the kill | {samples.Sum(s => s.Requeued)} |");
        report.AppendLine($"| Follow-ups pending in the outbox during the outage | {samples.Sum(s => s.PendingOutbox)} |");
        report.AppendLine($"| Ready after the broker restart, before publishing follow-ups | {samples.Sum(s => s.Restored)} |");
        report.AppendLine($"| Ready after publisher confirms, before worker restart | {samples.Sum(s => s.Waiting)} |");
        report.AppendLine($"| Follow-ups with one committed effect after worker restart | {samples.Count(s => s.Restart.FollowUps == 1)} |");
        report.AppendLine($"| Redeliveries counted by RabbitMQ after broker restart | {samples.Sum(s => s.Drained.Redelivered)} |");
        report.AppendLine($"| Ready or unacknowledged after the last replay | {samples.Sum(s => s.Drained.Ready + s.Drained.Unacked)} |");
        report.AppendLine();
        report.AppendLine("## Original reservation");
        report.AppendLine();
        report.AppendLine("Counts are cumulative committed reservations per order. Each reservation is two units. The separate follow-up reserves three units on a different order. A manual replay cannot erase a failed restart.");
        report.AppendLine();
        report.AppendLine("| # | Listener | Killed at | Guard | Custody | At kill | Restart | Same ID | New ID | Verdict | Findings |");
        report.AppendLine("|---|---|---|---|---|---:|---:|---:|---:|---|---|");
        foreach (var (c, s, a) in rows)
        {
            var findings = string.Join(", ", a.Findings.DefaultIfEmpty("—"));
            report.AppendLine($"| {c.Slot} | {c.Listener} | {c.Boundary} | {c.Guard} | {a.Custody} | " +
                $"{s.AtKill.Effects} | {s.Restart.Effects} | {s.SameId.Effects} | {s.FreshId.Effects} | {a.Verdict} | {findings} |");
        }
        Compare(FileName, JsonSerializer.Serialize(rows, Json) + "\n", write);
        Compare("results/outcomes.md", report.ToString(), write);
        Console.WriteLine(summary);
    }

    private static void Compare(string path, string text, bool write)
    {
        var content = text.ReplaceLineEndings("\n");
        if (write)
        {
            Directory.CreateDirectory("results");
            File.WriteAllText(path, content);
        }
        else if (File.ReadAllText(path).ReplaceLineEndings("\n") != content)
            throw new InvalidDataException($"Evidence differs from {path}");
    }
}
