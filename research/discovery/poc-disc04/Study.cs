using System.Text;
using Topology;

public static class Study
{
    private const string Evidence = "results/evidence.json";
    public static CaptureResult[] Replay() => Wire.Read<CaptureResult[]>(File.ReadAllText(Evidence));

    public static void Run(CaptureResult[] samples, bool write)
    {
        var declared = DefinitionReader.Read(File.ReadAllText(Cases.Fixture));
        if (samples.Length != Cases.All.Length || samples.Length != 18 ||
            Reconcile.Inspect(declared).Verdict != Verdict.Pass)
            throw new InvalidOperationException("Incomplete matrix");
        var rows = new StringBuilder();
        var passed = 0;
        var blocked = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var (name, data, observed) = samples[i];
            var trial = Cases.All[i];
            var plan = DefinitionReader.Read(Cases.Install(trial).ToJsonString());
            if (name != trial.Name || Wire.Write(plan) != Wire.Write(data))
                throw new InvalidDataException($"Deployment differs from the intended mutation in {name}");
            var result = Reconcile.Compare(declared, data);
            var expected = trial.Changes.Length == 0 ? Verdict.Pass : Verdict.Block;
            if (result.Verdict != expected || result.Issues.Length != 0 || string.Join(",", result.Changes) != trial.Changes)
                throw new InvalidOperationException($"Unexpected comparison for {name}. " + Wire.Write(result));

            var route = Routing.Effective(data, data.Queues.Single(q => q.Name == "stock"));
            var predicted = new Witness(Routing.Destinations(data, "orders", Cases.Key),
                Routing.Rejected(data, "stock", Cases.Key), route.Exchange!, route.Key ?? Cases.Key);
            var control = new Witness(trial.Normal.Split(','), trial.Rejected.Split(','), trial.Dlx, trial.DeadKey);
            if (Wire.Write(predicted) != Wire.Write(observed) || Wire.Write(observed) != Wire.Write(control))
                throw new InvalidOperationException($"Route mismatch for {name}. Predicted " + Wire.Write(predicted) +
                    "Observed " + Wire.Write(observed));
            if (result.Verdict == Verdict.Pass) passed++;
            else blocked++;
            rows.AppendLine($"| {i + 1} | {name} | {string.Join(", ", observed.Normal)} | {Label(observed.Dlx)} | " +
                $"{Label(observed.DeadKey)} | {string.Join(", ", observed.Rejected)} | {result.Verdict} | " +
                $"{string.Join(", ", result.Changes.DefaultIfEmpty("—"))} |");
        }

        var controls = Controls.Verify(declared, samples);
        if (passed != 4 || blocked != 14 || controls.Length != 53) throw new InvalidOperationException("Unexpected totals");
        var summary = $"Verified {samples.Length} deployments. Pass {passed}, Block {blocked}. " +
            $"{samples.Sum(s => s.Witness.Normal.Length)} normal and {samples.Sum(s => s.Witness.Rejected.Length)} " +
            $"dead-letter deliveries. {controls.Length} controls.";
        var report = new StringBuilder();
        report.AppendLine("# POC-DISC04 · RabbitMQ discovery results");
        report.AppendLine();
        report.AppendLine("[Experiment](../README.md) · [Declaration](../fixtures/declared.json) · [Evidence](evidence.json) · [Graph](graph.json)");
        report.AppendLine();
        report.AppendLine(summary);
        report.AppendLine();
        report.AppendLine("Each deployment received one order.created publication on orders. The test rejected the stock copy without requeue. Each resulting copy carried x-death for that rejection. An empty exchange name selects the default exchange.");
        report.AppendLine();
        report.AppendLine("| # | Deployment | Initial queues | Dead-letter exchange | Key | After rejection | Verdict | Changes |");
        report.AppendLine("|---|---|---|---|---|---|---|---|");
        report.Append(rows);
        report.AppendLine();
        report.AppendLine("## Model controls");
        report.AppendLine();
        report.AppendLine("Each check matched its expected result.");
        report.AppendLine();
        foreach (var check in controls) report.AppendLine($"- {check}");
        var baseline = samples[0].Observed;
        Compare("results/inventory.json", Wire.Write(baseline), write);
        Compare("results/graph.json", Wire.Write(Projection.Topics(baseline)), write);
        Compare(Evidence, Wire.Write(samples), write);
        Compare("results/outcomes.md", report.ToString(), write);
        Console.WriteLine(summary);
    }

    private static string Label(string name) => name == "" ? "`\"\"`" : $"`{name}`";

    private static void Compare(string path, string actual, bool write)
    {
        var content = actual.ReplaceLineEndings("\n");
        if (write)
        {
            Directory.CreateDirectory("results");
            File.WriteAllText(path, content);
        }
        else if (File.ReadAllText(path).ReplaceLineEndings("\n") != content)
            throw new InvalidDataException($"Evidence changed in {path}");
    }
}
