using Discovery;
using System.Text;

public sealed record Replay(string Case, int Publications, int Bindings, int Receipts, Report Graph, string Mq06Verdict);
public sealed record Probe(string Name, Quality Quality, string Outcome);

public static class Results
{
    public static void Compare(Graph example, Replay[] replays, Probe[] probes, bool write)
    {
        var table = new StringBuilder("""
            # POC-DISC01 · Observed results

            [Experiment](../README.md) · [Example graph](graph.json) · [Full report](evidence.json)

            Every row reproduced the original publications, bindings and receipts as well as the MQ06
            verdict, findings, service edges and cycle groups. Discovery quality describes the evidence
            available to a checker. MQ06 independently evaluates that evidence against its contracts.

            | MQ06 case | Publications | Bindings | Receipts | Entities | Relations | Discovery | MQ06 |
            |---|---:|---:|---:|---:|---:|---|---|

            """);
        foreach (var row in replays)
            table.AppendLine($"| {row.Case} | {row.Publications} | {row.Bindings} | {row.Receipts} | " +
                $"{row.Graph.Entities} | {row.Graph.Relations} | {row.Graph.Quality} | {row.Mq06Verdict} |");
        table.AppendLine().AppendLine("## Model and input checks").AppendLine()
            .AppendLine("| Case | Quality | Observed outcome |").AppendLine("|---|---|---|");
        foreach (var probe in probes) table.AppendLine($"| {probe.Name} | {probe.Quality} | {probe.Outcome} |");

        void Check(string path, string content)
        {
            content = content.ReplaceLineEndings("\n");
            if (write) File.WriteAllText(path, content);
            else if (File.ReadAllText(path).ReplaceLineEndings("\n") != content)
                throw new InvalidOperationException($"Evidence changed in {path}");
        }
        if (write) Directory.CreateDirectory("results");
        Check("graph.schema.json", Experiment.Schema());
        Check("results/graph.json", Wire.Write(example));
        Check("results/evidence.json", Wire.Write(new { replays, probes }));
        Check("results/outcomes.md", table.ToString());
        Console.WriteLine($"Verified {replays.Length} MQ06 replays and {probes.Length} model checks.");
    }
}
