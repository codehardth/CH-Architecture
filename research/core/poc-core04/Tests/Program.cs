using System.Text.Json;
using Architecture.Plugins;
using Architecture.Reader;

var spec = Binding.Gate(Node.Parse(File.ReadAllText("../../fcis/poc-13/architecture.yaml")));
var jobs = Registry.Plan(spec).ToDictionary(j => j.Slot);
var probes = new SortedDictionary<string, string>(StringComparer.Ordinal);

async Task Probe(string mode, string expected, string slot = "backend", string verdict = "check-failed")
{
    var job = jobs[slot];
    var peer = mode == "missing-plugin"
        ? new Plugin(job.Plugin.Id, "./Tests/no-such-plugin", [])
        : new Plugin(job.Plugin.Id, "python3", ["-I", "Tests/plugin.py", mode]);
    var result = await Transport.Run(job with { Plugin = peer }, new string('a', 64), TimeSpan.FromSeconds(3));
    var observed = result.Failure ?? result.Check.Status;
    if (observed != expected || result.Check.Status != verdict ||
        result.Check.Slot != slot || verdict != "check-failed" && result.Evidence is null || verdict == "check-failed" && result.Check.Exit != 2)
        throw new Exception($"{mode}: expected {expected}/{verdict}, got {observed}/{result.Check.Status}");
    probes.Add(mode, observed);
}

await Probe("valid", "pass", verdict: "pass");
await Probe("valid-review", "review", "sse", "review");
await Probe("valid-block", "block", "ws", "block");
await Probe("valid-failure", "plugin-failure");
await Probe("bad-version", "version");
await Probe("handshake-exit", "handshake-exit");
await Probe("missing-capability", "capabilities");
await Probe("duplicate-capability", "capabilities");
await Probe("missing-plugin", "start");
await Probe("hang", "timeout");
await Probe("flood", "output-limit");
await Probe("exit-mismatch", "exit-mismatch");
await Probe("unknown-status", "unknown-status");
await Probe("missing-evidence", "missing-evidence");
await Probe("missing-coverage", "missing-coverage");
await Probe("unknown-field", "invalid-shape");
foreach (var mode in new[] { "wrong-plugin", "wrong-slot", "wrong-operation", "stale-id", "stale-manifest" })
    await Probe(mode, "wrong-request");
foreach (var mode in new[] { "crash", "extra-output", "bad-utf8", "invalid-text", "duplicate-key", "lost-telemetry" })
    await Probe(mode, "invalid-response");
foreach (var mode in new[] { "cycle", "orphan", "assembly-mismatch" })
    await Probe(mode, "block", verdict: "block");
foreach (var mode in new[] { "no-layer", "skipped", "failed-build", "no-core-block", "unbuilt-purity" })
    await Probe(mode, "incomplete-build");
foreach (var mode in new[] { "wrong-policy", "duplicate-rule", "drop-FC012", "drop-FC012U", "drop-DU001", "drop-AR001" })
    await Probe(mode, "missing-analyzer");
await Probe("hidden-error", "diagnostic-mismatch");
await Probe("no-visit", "frontend-evidence", "frontend");
await Probe("hidden-driver", "database-evidence", "database");
await Probe("missing-client", "invalid-response", "rest");
await Probe("missing-buf", "invalid-response", "grpc");
await Probe("direction", "stream-evidence", "sse");
await Probe("status-disagreement", "status-mismatch", "ws");
Console.WriteLine(JsonSerializer.Serialize(probes));
