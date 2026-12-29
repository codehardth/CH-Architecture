using System.Diagnostics;
using ArchitectureGraph;

// Measure the same CLI query engine in process. Never include source identifiers in timing reports.
internal static class Profile
{
    public static object Measure(string file, Query[] queries, int samples)
    {
        if (samples is < 1 or > 10000) throw new InvalidDataException("Invalid sample count");
        var timer = Stopwatch.StartNew();
        var snapshot = Codec.Load(File.ReadAllText(file));
        var reloadMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var run = QueryRunner.Prepare(snapshot);
        var indexMs = timer.Elapsed.TotalMilliseconds;
        var first = run(queries);
        if (first.Results.Any(r => r.Truncated)) throw new InvalidDataException("Truncated benchmark");
        var expected = Codec.Write(first);
        var times = new double[samples];
        for (int i = 0; i < samples; i++)
        {
            timer.Restart();
            var result = run(queries);
            times[i] = timer.Elapsed.TotalMilliseconds;
            if (Codec.Write(result) != expected) throw new InvalidDataException("Warm result drift");
        }
        Array.Sort(times);
        double Percentile(double p) => times[(int)Math.Ceiling(p * samples) - 1];
        return new
        {
            snapshot.Graph.Complete, nodes = snapshot.Graph.Nodes.Length, edges = snapshot.Graph.Edges.Length,
            reloadMs, indexMs, batch = queries.Length, samples,
            p50Ms = Percentile(.50), p95Ms = Percentile(.95), p99Ms = Percentile(.99),
            peakBytes = Process.GetCurrentProcess().PeakWorkingSet64,
            matches = first.Results.Sum(r => r.Matches.Length)
        };
    }
}
