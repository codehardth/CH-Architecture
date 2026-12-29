using Resolution;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

// Prints timings for this machine. Nothing here is compared in CI.
public static class Benchmark
{
    private static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);

    private static async Task<double> Time(int repeats, Func<Task> action)
    {
        // Long enough for the JIT to finish optimizing before the first measurement.
        for (var warm = Stopwatch.StartNew(); warm.ElapsedMilliseconds < 1500;) await action();
        var values = new List<double>();
        for (var i = 0; i < repeats; i++)
        {
            var start = Stopwatch.GetTimestamp();
            await action();
            values.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        return Median(values);
    }

    public static async Task Run(string opa)
    {
        using var server = Process.Start(new ProcessStartInfo(opa,
            ["run", "--server", "--addr", "127.0.0.1:48181", "--log-level", "error", "resolution.rego"]))!;
        try
        {
            using var http = new HttpClient { BaseAddress = new("http://127.0.0.1:48181/") };
            for (var i = 0; ; i++)
                try { (await http.GetAsync("health")).EnsureSuccessStatusCode(); break; }
                catch (HttpRequestException) when (i < 100) { await Task.Delay(50); }
            // Another server on the port would answer the health check while ours fails to start.
            await Task.Delay(300);
            if (server.HasExited) throw new InvalidOperationException("OPA did not start. Port 48181 may be in use");
            Console.WriteLine("| Facts | C# engine | C# with JSON in and out | OPA evaluation | OPA over HTTP |");
            Console.WriteLine("|---:|---:|---:|---:|---:|");
            foreach (var item in new[] { Corpus.Recorded().ElementAt(2), Corpus.Large(100), Corpus.Large(1000) })
            {
                var repeats = item.Input.Facts.Length > 500 ? 30 : 300;
                var text = JsonSerializer.Serialize(Corpus.ToRequest(item), Wire.Options);
                var body = $"{{\"input\":{text}}}";
                var inside = new Queue<double>();
                var engine = await Time(repeats, () => { Resolver.Run(item.Input, item.Policy, item.Today); return Task.CompletedTask; });
                var whole = await Time(repeats, () =>
                {
                    var r = JsonSerializer.Deserialize<Request>(text, Wire.Options)!;
                    JsonSerializer.Serialize(Resolver.Run(new(r.Facts, r.Issues), r.Policy, r.Today), Wire.Options);
                    return Task.CompletedTask;
                });
                var remote = await Time(repeats, async () =>
                {
                    using var content = new StringContent(body, new MediaTypeHeaderValue("application/json"));
                    using var response = await http.PostAsync("v1/data/ch/resolution/report?metrics=true", content);
                    using var json = JsonDocument.Parse(await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync());
                    if (json.RootElement.GetProperty("result").GetProperty("decisions").GetArrayLength() != item.Input.Facts.Length)
                        throw new InvalidDataException("Missing decisions");
                    inside.Enqueue(json.RootElement.GetProperty("metrics").GetProperty("timer_rego_query_eval_ns").GetDouble() / 1e6);
                });
                Console.WriteLine($"| {item.Input.Facts.Length} | {engine:F3} ms | {whole:F3} ms | {Median(inside.TakeLast(repeats).ToList()):F2} ms | {remote:F2} ms |");
            }
        }
        finally { server.Kill(); server.WaitForExit(); }
    }
}
