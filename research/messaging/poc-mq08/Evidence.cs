using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class Evidence
{
    private const string JsonFile = "results/evidence.json";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true
    };

    public static void Verify(Scenario test, Trace trace)
    {
        void Check(bool ok, string aspect)
        {
            if (!ok) throw new InvalidOperationException($"{test.Name} failed {aspect}");
        }
        Check(trace.Name == test.Name, "case identity");
        Check(trace.Frames.Select(f => f.Step).SequenceEqual(test.Steps.Prepend(Step.Start)), "checkpoint coverage");
        Check(trace.Frames[0] == new Frame(Step.Start, new State(), 1), "initial state");
        var expected = test.Operations.Select(c => c switch
        {
            'R' => Op.Reserve, 'C' => Op.Charge, 'L' => Op.Release, 'F' => Op.Refund,
            _ => throw new InvalidOperationException("Unknown operation")
        });
        Check(trace.Journal.Select(r => r.Op).SequenceEqual(expected), "participant operation order");

        var successful = new HashSet<Op>();
        foreach (var r in trace.Journal)
        {
            var failed = r.Notice is Notice.ReleaseFailed or Notice.RefundFailed;
            var repeat = !failed && !successful.Add(r.Op);
            Check(r.Reused == (repeat && test.Rule != Rule.RepeatEffects), "business claim");
            var delta = r.Reused ? (0, 0) : r.Notice switch
            {
                Notice.Reserved => (2, 0), Notice.Released => (-2, 0),
                Notice.Charged => (0, 1200), Notice.Refunded => (0, -1200),
                Notice.Declined or Notice.Unavailable or Notice.ReleaseFailed or Notice.RefundFailed => (0, 0),
                _ => throw new InvalidOperationException("Unexpected participant notice")
            };
            Check(delta == (r.Units, r.Cents), "participant delta");
        }
        Check(trace.Journal.Count(r => r.Notice is Notice.ReleaseFailed or Notice.RefundFailed)
            == (test.Fault switch { Fault.BothOnce => 2, Fault.RefundOnce or Fault.ReleaseOnce => 1, _ => 0 }),
            "failed compensation");
        Check(trace.SagaConflicts == (test.Steps.Contains(Step.ResumeHeld) ? 1 : 0), "saga write conflict");
        Check(trace.Journal.Any(r => r.Notice == Notice.Declined) == (test.Fault == Fault.Decline), "decline");
        Check(trace.Journal.Any(r => r.Notice == Notice.Unavailable) == (test.Fault == Fault.OutOfStock), "stock denial");

        for (var i = 1; i < trace.Frames.Length; i++)
        {
            var now = trace.Frames[i];
            var prior = trace.Frames[i - 1];
            if (now.Step == Step.StaleFailure && test.Rule != Rule.Unfenced)
                Check(now.State == prior.State && now.Receipts == prior.Receipts, "stale attempt isolation");
            if (now.Step == Step.Retry)
                Check(now.Receipts == prior.Receipts + 1 && trace.Journal[now.Receipts - 1].Attempt == 2,
                    "compensation attempt identity");
            if (now.Step is Step.Restart or Step.EarlyTimer or Step.HoldPayment or Step.HoldDeadline)
                Check(now.State == prior.State && now.Receipts == prior.Receipts, "stable state");
            if (now.Step == Step.ForeignPayment && test.Rule != Rule.AcceptForeign)
                Check(now.State == prior.State with { ForeignRejected = 1 } && now.Receipts == prior.Receipts,
                    "cross-order isolation");
            if (now.Step is Step.Deadline or Step.ScheduledTimer && Checkout.Status(prior.State) == Phase.Open)
                Check(now.State.Cancelling, "deadline transition");
            if (now.Step is Step.RefundReply or Step.ReleaseReply && i + 1 < trace.Frames.Length &&
                trace.Frames[i + 1].Step == Step.Retry)
                Check(now.State.Stock == Stock.ReleaseFailed || now.State.Funds == Funds.RefundFailed,
                    "failed compensation retained");
        }
        var decision = Invariants.Evaluate(trace);
        Check(decision == new Decision(test.Expected, test.Reason), $"decision {decision}");
    }

    public static void Replay() =>
        Compare(JsonSerializer.Deserialize<Trace[]>(File.ReadAllText(JsonFile), Options)!, false);

    public static void Compare(Trace[] rows, bool write)
    {
        if (rows.Length != Scenario.All.Length || rows.Select(t => t.Name).Distinct().Count() != rows.Length)
            throw new InvalidOperationException("Incomplete saga matrix");
        for (var i = 0; i < rows.Length; i++) Verify(Scenario.All[i], rows[i]);
        var report = new StringBuilder("""
            # POC-MQ08 · Observed results

            [Experiment](../README.md) · [Persisted checkpoints and participant journals](evidence.json)

            Commands include failed and repeated attempts. R reserves two units, C charges 1,200 cents,
            L releases the reservation and F refunds the payment. Held and net cents are signed sums of
            committed effects. A positive amount remains charged, a negative amount indicates excess refunds.
            A held reply loads the saga before a competing reply commits, then loses its write and is retried.
            The verdict checks every recorded checkpoint, including those before a late reply arrives.

            | Case | Commands | Final phase | Held | Net cents | Verdict | Reason |
            |---|---|---|---:|---:|---|---|

            """);
        foreach (var trace in rows)
        {
            var decision = Invariants.Evaluate(trace);
            var balance = Invariants.Net(trace.Journal);
            var commands = string.Join(" → ", trace.Journal.Select(r => r.Op switch
            {
                Op.Reserve => "R", Op.Charge => "C", Op.Release => "L", Op.Refund => "F",
                _ => throw new InvalidOperationException()
            }));
            report.AppendLine($"| {trace.Name} | {commands} | {Checkout.Status(trace.Frames[^1].State)} " +
                $"| {balance.Units} | {balance.Cents} | {decision.Verdict} | {decision.Reason} |");
        }
        void Check(string path, string content)
        {
            if (write)
            {
                Directory.CreateDirectory("results");
                File.WriteAllText(path, content.ReplaceLineEndings("\n"));
            }
            else if (File.ReadAllText(path).ReplaceLineEndings("\n") != content.ReplaceLineEndings("\n"))
                throw new InvalidOperationException($"Evidence drift in {path}");
        }
        Check(JsonFile, JsonSerializer.Serialize(rows, Options) + "\n");
        Check("results/outcomes.md", report.ToString());
        Console.WriteLine($"Verified {rows.Length} scenarios. " +
            string.Join(", ", rows.GroupBy(r => Invariants.Evaluate(r).Verdict).Select(g => $"{g.Key} {g.Count()}")));
    }
}
