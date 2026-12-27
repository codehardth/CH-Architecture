using System.Text.Json;
using static Architecture.Plugins.Protocol;

namespace Architecture.Plugins;

// A capability claim alone cannot satisfy a check. Validate evidence from the actual adapters.
internal static class Coverage
{
    private static readonly string[] LayerRules = ["AR001", "AR003", "AR005", "AR006", "CH0001", "IM001",
        "DU000", "DU001", "DU002", "DU003", "DU004", "DU005"];

    private static void Backend(string status, JsonElement report)
    {
        var diagnostics = report.GetProperty("diagnostics");
        var coverage = report.GetProperty("coverage");
        var skipped = report.GetProperty("skipped");
        var layers = coverage.EnumerateObject().Select(p => p.Name).ToHashSet();
        Require(diagnostics.ValueKind == JsonValueKind.Array && skipped.ValueKind == JsonValueKind.Array,
            "invalid-build");
        // A project cycle or inventory mismatch blocks before the build, so no layer can have a receipt.
        if (status == "block" && report.GetProperty("buildExit").ValueKind == JsonValueKind.Null)
        {
            var errors = diagnostics.EnumerateArray().Select(d => d.GetProperty("severity").GetString() == "error"
                ? d.GetProperty("id").GetString() : null).ToArray();
            Require(layers.Count == 0 && skipped.GetArrayLength() == 0 &&
                errors.All(id => id is "AR002" or "AR003" or "AR004") &&
                errors.Any(id => id is "AR002" or "AR003"), "incomplete-build");
            return;
        }
        var halted = status == "block" && diagnostics.EnumerateArray().Any(d =>
            d.GetProperty("severity").GetString() == "error");
        string[] roles = ["Core", "Infrastructure", "Shell"];
        Require(layers.IsSubsetOf(roles), "unknown-layer");
        // Blocking compiler errors may prevent downstream projects from building.
        var buildExit = report.GetProperty("buildExit").GetInt32();
        Require(layers.Contains("Core") && Exact(skipped, roles.Except(layers).ToArray()) &&
            (halted || layers.SetEquals(roles) && buildExit == 0), "incomplete-build");
        foreach (var name in layers)
        {
            var receipt = coverage.GetProperty(name);
            string[] rules = name == "Core" ? [.. LayerRules, "FC012", "FC012U"] : LayerRules;
            Require(receipt.GetProperty("policyMatched").GetBoolean() &&
                Exact(receipt.GetProperty("rules"), rules), "missing-analyzer");
        }
        Require(!diagnostics.EnumerateArray().Any(d => d.GetProperty("id").GetString() is "AR006" or "DU000"),
            "analyzer-failure");
        Require((status == "pass") == (diagnostics.GetArrayLength() == 0) &&
            (status != "review" || diagnostics.EnumerateArray().All(d =>
                d.GetProperty("severity").GetString() == "warning")), "diagnostic-mismatch");
    }

    public static void Verify(string slot, string status, JsonElement e)
    {
        bool clean = status == "pass";
        int Count(string key) => e.GetProperty(key).GetArrayLength();
        if (slot is "backend" or "frontend" or "rest" or "sse" or "ws")
            Require(e.GetProperty("status").GetString() == status, "status-mismatch");
        switch (slot)
        {
            case "backend":
                Backend(status, e);
                break;
            case "frontend":
                var findings = e.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("status").GetString()).ToArray();
                Require(Count("visited") > 0 && findings.All(s => s is "review" or "block") &&
                    status == (findings.Length == 0 ? "pass" : findings.Contains("block") ? "block" : "review"),
                    "frontend-evidence");
                break;
            case "database":
                var rules = e.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("rule").GetString()).ToArray();
                Require(rules.All(r => r is "DB001" or "DB002" or "DB001U") &&
                    status == (rules.Length == 0 ? "pass" : rules.All(r => r == "DB001U") ? "review" : "block"),
                    "database-evidence");
                break;
            case "rest":
                var changes = Count("wire") + Count("compiler") + Count("watch") + Count("diff");
                Require(e.GetProperty("hash").GetString() is { Length: 64 } hash && hash.All(Uri.IsHexDigit) &&
                    clean == (changes == 0), "rest-evidence");
                break;
            case "grpc":
                var diffs = e.GetProperty("diffs");
                var issues = diffs.GetProperty("WIRE_JSON").GetArrayLength() +
                    diffs.GetProperty("FILE").GetArrayLength() + Count("unsupported");
                Require(clean == (issues == 0 && !e.GetProperty("missingService").GetBoolean()), "grpc-evidence");
                break;
            case "sse" or "ws":
                var reason = e.GetProperty("reason").GetString();
                Require(!string.IsNullOrWhiteSpace(reason) && clean == (reason == "matched") &&
                    (!clean || e.GetProperty("payloadOnly").GetBoolean()), "stream-evidence");
                break;
            default: throw new Rejected("unknown-slot");
        }
    }
}
