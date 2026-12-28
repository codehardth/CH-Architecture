using Adapters;
using Discovery;
using System.Text;

namespace Shop;

public static class Study
{
    private const string Evidence = "results/evidence.json";
    public static Observation[] Replay() => Wire.Read<Observation[]>(File.ReadAllText(Evidence));

    // The oracle is separate from the adapters and the broker reader.
    private static void Verify(Observation s, int i)
    {
        var (engine, trial) = Matrix()[i];
        var w = engine == Engine.Wolverine;
        const string placed = "Shop.OrderPlaced";
        var expected = new List<Listener>
        {
            new("inventory", trial.Queue, placed, "Shop." + (trial.Alternate ? "Replacement" : "Stock") +
                (w ? "Handler" : "Consumer"), !trial.Temporary, w ? trial.Mode : Processing.Unknown)
        };
        if (trial.Fanout)
            expected.Insert(0, new("accounting", "audit", placed, w ? "Shop.AuditHandler" : "Shop.AuditConsumer",
                true, w ? Processing.Inline : Processing.Unknown));
        var route = new Route(placed, trial.Exchange);
        if (s.Engine != engine || s.Scenario != trial.Name || s.Publisher != trial.Sender ||
            !s.Routes.SequenceEqual([new Route("Shop.OrderCancelled", "cancellations"), route]) ||
            s.Published != route || s.RoutingKey != "" || !s.Listeners.SequenceEqual(expected) ||
            !s.Destinations.SequenceEqual(expected.Select(x => new Target(x.Queue, x.Durable))) ||
            !s.Receipts.SequenceEqual(expected.Select(x => new Receipt(x.Service, x.Queue, x.Handler, placed))) ||
            s.InboxRow != (trial.Mode == Processing.Durable ? true : trial.Storage ? false : (bool?)null))
            throw new InvalidDataException($"Unexpected observation for {engine} / {trial.Name}");
        var check = Analysis.Inspect(s);
        if (check.Verdict != (w ? Verdict.Pass : Verdict.Review) ||
            string.Join(",", check.Gaps) != (w ? "" : "UnknownProcessing"))
            throw new InvalidDataException("Adapter and traffic disagree");
    }

    private static (Engine, Trial)[] Matrix() => Trial.Common.Concat(Trial.WolverineOnly)
        .Select(t => (Engine.Wolverine, t)).Concat(Trial.Common.Select(t => (Engine.MassTransit, t))).ToArray();

    private static string Expected(string scenario) => scenario switch
    {
        "baseline" or "storage without inbox" => "",
        "changed publisher" => "PublisherChanged",
        "moved queue" => "AddedQueue, RemovedQueue",
        "moved exchange" => "RouteChanged",
        "replaced handler" => "HandlerChanged",
        "fanout" => "AddedQueue",
        "temporary queue" => "QueueDurabilityChanged",
        "buffered" or "persistent inbox" => "ProcessingChanged",
        _ => throw new InvalidDataException("Unknown scenario")
    };

    public static void Run(Observation[] samples, bool write)
    {
        if (samples.Length != 17 || samples.Length != Matrix().Length)
            throw new InvalidDataException("Incomplete matrix");
        var report = new StringBuilder();
        report.AppendLine("# POC-DISC05 · Framework discovery results");
        report.AppendLine();
        report.AppendLine("[Experiment](../README.md) · [Observations](evidence.json) · [Wolverine traffic graph](graph.json)");
        report.AppendLine();
        var summary = $"Verified {samples.Length} isolated deployments, {samples.Length} publications and " +
            $"{samples.Sum(s => s.Receipts.Length)} handler receipts.";
        report.AppendLine(summary);
        report.AppendLine();
        report.AppendLine("Each row exercised OrderPlaced. Both frameworks also resolved OrderCancelled to cancellations. " +
            "That lookup supplies no evidence of a publication. Each comparison uses its own framework baseline.");
        report.AppendLine();
        report.AppendLine("| Framework | Scenario | Publisher | Exchange | Destinations | Queue durable | Processing | vs baseline | Difference |");
        report.AppendLine("|---|---|---|---|---|---|---|---|---|");
        for (var i = 0; i < samples.Length; i++)
        {
            var s = samples[i];
            Verify(s, i);
            var baseline = samples.Single(x => x.Engine == s.Engine && x.Scenario == "baseline");
            var result = Analysis.Compare(baseline, s);
            var changes = string.Join(", ", result.Changes);
            var expected = Expected(s.Scenario) != "" ? Verdict.Block :
                s.Engine == Engine.Wolverine ? Verdict.Pass : Verdict.Review;
            if (result.Verdict != expected || changes != Expected(s.Scenario) ||
                string.Join(",", result.Gaps) != (s.Engine == Engine.Wolverine ? "" : "UnknownProcessing"))
                throw new InvalidOperationException($"Unexpected drift for {s.Scenario}");
            report.AppendLine($"| {s.Engine} | {s.Scenario} | {s.Publisher} | {s.Published.Exchange} | " +
                $"{string.Join(", ", s.Destinations.Select(q => q.Queue))} | {s.Destinations.First().Durable} | " +
                $"{s.Listeners.First().Mode} | {result.Verdict} | {(changes == "" ? "—" : changes)} |");
        }
        report.AppendLine();
        report.AppendLine("All 14 changes were intentional. MassTransit retained UnknownProcessing in all seven cases. " +
            "The PostgreSQL check found a Handled inbox row for the Wolverine persistent case. " +
            "Storage without inbox used the same database setup with an Inline listener and left no row. " +
            "A null inboxRow means the lab did not query an inbox for that case.");
        var graph = Projection.Traffic(samples);
        if (Wire.Inspect(graph).Quality != Quality.Complete ||
            graph.Facts.Count(f => f.Relation == Relation.PublishedBy) != 10 ||
            graph.Facts.Count(f => f.Relation == Relation.ConsumedBy) != 11 ||
            graph.Facts.Any(f => f.Subject.Name.Contains("Cancelled", StringComparison.Ordinal)))
            throw new InvalidOperationException("Traffic projection changed");
        Save(Evidence, Wire.Write(samples), write);
        Save("results/graph.json", Wire.Write(graph), write);
        Save("results/outcomes.md", report.ToString().ReplaceLineEndings("\n"), write);
        Console.WriteLine(summary);
    }

    private static void Save(string path, string value, bool write)
    {
        if (write) File.WriteAllText(path, value);
        else if (File.ReadAllText(path).ReplaceLineEndings("\n") != value)
            throw new InvalidDataException("Changed evidence in " + path);
    }
}
