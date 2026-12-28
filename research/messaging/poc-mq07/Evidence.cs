using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record Observation(string Name, Schedule Schedule, Strategy Strategy, uint Consumers, int Publications,
    int HandlerRetries, int CasMisses, bool DifferentWorkers, bool RecoveredSameId, History? Checkpoint,
    History Final, History? OtherOrder, Decision Decision);

public static class Evidence
{
    private const string FileName = "results/evidence.json";
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Verify(Scenario test, Observation row)
    {
        void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException($"{test.Name}: {reason} {JsonSerializer.Serialize(row)}");
        }
        var s = test.Schedule;
        var guarded = test.Strategy == Strategy.Sequenced;
        var racing = s is Schedule.Parallel or Schedule.Retry or Schedule.Join;
        var crash = s is Schedule.CrashBefore or Schedule.CrashStaged or Schedule.CrashAfter or Schedule.CrashDrain;
        Require(row.Name == test.Name && row.Schedule == s && row.Strategy == test.Strategy, "wrong fixture");
        Require(row.Decision == Policy.Evaluate(test.Strategy, row.Consumers, row.Final)
            && row.Decision == new Decision(test.Expected, test.Reason), "wrong decision");
        Require(row.Publications == s switch
        {
            Schedule.OtherKey => 6, Schedule.Conflict or Schedule.DuplicateRace => 4,
            Schedule.Gap => 2, _ => 3
        }, "publish count");
        Require(row.Consumers == (racing || s is Schedule.ParallelClean or Schedule.DuplicateRace or Schedule.OtherKey
            ? 2 : 1), "broker consumer count");
        Require(row.DifferentWorkers == (racing || s is Schedule.DuplicateRace or Schedule.OtherKey), "worker overlap");
        Require(row.HandlerRetries == (s == Schedule.Retry ? 1 : 0), "retry count");
        Require(row.CasMisses == (s == Schedule.DuplicateRace && test.Strategy != Strategy.ReadThenWrite ? 1 : 0), "lost update control");
        Require(row.RecoveredSameId == crash, "recovery");
        Require((row.OtherOrder != null) == (s == Schedule.OtherKey), "other key");
        if (row.OtherOrder != null) Require(Policy.Evaluate(test.Strategy, row.Consumers, row.OtherOrder).Verdict == "Pass", "other order");

        int[] effects = s switch
        {
            Schedule.Gap => [1],
            Schedule.Reversed when test.Strategy == Strategy.SkipGap => [1, 2],
            Schedule.CrashAfter when !guarded => [1, 2, 2, 3],
            Schedule.DuplicateRace when test.Strategy == Strategy.ReadThenWrite => [1, 2, 2, 3],
            _ when !guarded && (racing || s == Schedule.Reversed) => [1, 3, 2],
            _ => [1, 2, 3]
        };
        Require(row.Final.Effects.SequenceEqual(effects) && row.Final.Version == effects[^1], "commit sequence");
        Require(row.Final.Pending.SequenceEqual(s == Schedule.Gap ? [3] : Array.Empty<int>()), "pending work");
        Require(row.Final.PaidUnits == (s == Schedule.Gap ? null : 1), "original payment");
        Require(row.Final.Conflicts == (s == Schedule.Conflict ? 1 : 0), "conflicting replay");

        var checkpoint = row.Checkpoint;
        Require((checkpoint == null) == (s is Schedule.Serial or Schedule.ParallelClean or Schedule.Conflict), "checkpoint");
        if (checkpoint == null) return;
        var ahead = racing || s is Schedule.Reversed or Schedule.Gap;
        int[] atPause = s is Schedule.CrashAfter or Schedule.CrashDrain or Schedule.DuplicateRace ? [1, 2]
            : ahead && test.Strategy == Strategy.Blind ? [1, 3] : [1];
        Require(checkpoint.Effects.SequenceEqual(atPause) && checkpoint.Version == atPause[^1], "paused effects");
        int[] pending = s == Schedule.CrashStaged ? [2] : s == Schedule.CrashDrain || ahead && guarded ? [3] : [];
        Require(checkpoint.Pending.SequenceEqual(pending), "paused slots");
    }

    // The live schedules never reach these outcomes when the store and harness work.
    // Explicit histories keep the policy from accepting them unnoticed.
    public static void CheckPolicy()
    {
        var clean = new History(3, [1, 2, 3], [], 0, 1);
        (string Name, uint Consumers, History History, Decision Expected)[] cases =
        [
            ("complete lifecycle", 1, clean, new("Pass", "Contiguous")),
            ("no consumer observed", 0, clean, new("CheckFailed", "NoConsumerEvidence")),
            ("version ahead of effects", 1, clean with { Effects = [1, 2] }, new("Block", "StateMismatch")),
            ("changed paid units", 1, clean with { PaidUnits = 99 }, new("Block", "StateMismatch")),
            ("next slot never drained", 1, new(2, [1, 2], [3], 0, 1), new("Block", "StalledWork")),
            ("applied slot still pending", 1, clean with { Pending = [3] }, new("Block", "StalledWork"))
        ];
        foreach (var (name, consumers, history, expected) in cases)
        {
            var actual = Policy.Evaluate(Strategy.Sequenced, consumers, history);
            if (actual != expected) throw new InvalidOperationException($"Policy case {name}: {actual}");
        }
        Console.WriteLine($"Verified {cases.Length} policy cases");
    }

    public static void Replay()
    {
        var rows = JsonSerializer.Deserialize<Observation[]>(File.ReadAllText(FileName), Options)!;
        if (rows.Length != Scenario.All.Length) throw new InvalidOperationException("Incomplete replay");
        for (var i = 0; i < rows.Length; i++) Verify(Scenario.All[i], rows[i]);
        Compare(rows, false);
    }

    public static void Compare(Observation[] rows, bool write)
    {
        if (rows.Length != Scenario.All.Length || rows.Select(r => r.Name).Distinct().Count() != rows.Length)
            throw new InvalidOperationException("Incomplete ordering matrix");
        var report = new StringBuilder("""
            # POC-MQ07 · Observed results

            [Experiment](../README.md) · [Observed histories and checkpoints](evidence.json)

            Each sequence lists the versions committed for one order. The paused column shows the state
            before releasing the held worker, supplying the missing version or starting the replacement.
            Waiting lists versions stored at that checkpoint. Consumers counts the listeners observed on
            the initial queue, updated after the join. Each restart used one replacement for the payment.

            | Case | Consumers | Paused | Waiting | Final commits | Verdict | Reason |
            |---|---:|---|---|---|---|---|

            """);
        static string Versions(int[]? values) => values is { Length: > 0 } ? string.Join(" → ", values) : "—";
        foreach (var row in rows)
        {
            report.AppendLine($"| {row.Name} | {row.Consumers} | {Versions(row.Checkpoint?.Effects)} " +
                $"| {Versions(row.Checkpoint?.Pending)} | {Versions(row.Final.Effects)} " +
                $"| {row.Decision.Verdict} | {row.Decision.Reason} |");
        }

        void Check(string path, string data)
        {
            if (write)
            {
                Directory.CreateDirectory("results");
                File.WriteAllText(path, data.ReplaceLineEndings("\n"));
            }
            else if (File.ReadAllText(path).ReplaceLineEndings("\n") != data.ReplaceLineEndings("\n"))
                throw new InvalidOperationException($"Evidence changed in {path}");
        }
        Check(FileName, JsonSerializer.Serialize(rows, Options) + "\n");
        Check("results/outcomes.md", report.ToString());
        Console.WriteLine($"Verified {rows.Length} scenarios. " +
            string.Join(", ", rows.GroupBy(r => r.Decision.Verdict).Select(g => $"{g.Key} {g.Count()}")));
    }
}
