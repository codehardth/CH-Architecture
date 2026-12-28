using AuthenticationBoundary;
using AuthenticationBoundary.AspNetCore;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class Experiment
{
    public static string Json<T>(T value) => JsonSerializer.Serialize(value, new JsonSerializerOptions
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    }).ReplaceLineEndings("\n") + "\n";

    // Independent fixture oracle. These paths and audiences never enter the inspector.
    private static int Expected(string path, bool fallback, string input) => (path, input) switch
    {
        ("/orders/status", _) => 200,
        ("/info", _) when !fallback => 200,
        ("/billing", "Billing") => 200,
        ("/billing", _) => 401,
        ("/audit", "NoStaff") => 403,
        (_, "Orders" or "NoStaff") => 200,
        _ => 401
    };

    private static void Require(bool result, string label)
    {
        if (!result) throw new InvalidOperationException("Failed " + label);
    }

    private static void VerifyReport(Report report, bool fallback)
    {
        string[] paths = ["/audit", "/billing", "/info", "/orders/list", "/orders/status", "/profile"];
        Require(report.Endpoints.Select(r => r.Route.Endpoint).SequenceEqual(paths.Select(p => "GET " + p)),
            "method and route inventory");
        Require(report.Verdict == Verdict.Review && report.Issues.Length == 0, "review exposed routes");
        foreach (var result in report.Endpoints)
        {
            var route = result.Route;
            var path = route.Endpoint[4..];
            var selection = path switch
            {
                "/info" => fallback ? Source.Fallback : Source.None,
                "/audit" or "/billing" => Source.Explicit,
                _ => Source.Default
            };
            Require(route.Policy == selection && route.Anonymous == (path == "/orders/status"), "policy on " + path);
            if (route.Anonymous)
                Require(result.Findings is [{ Code: "AllowAnonymous" }], "anonymous override");
            else if (selection == Source.None)
                Require(result.Findings is [{ Code: "NoPolicy" }] && route.Schemes.Length == 0, "bare route");
            else
                Require(result.Verdict == Verdict.Configured && result.Findings.Length == 0, "JWT settings on " + path);
            if (selection != Source.None)
            {
                Require(route.RequiresIdentity && route.PolicySchemes == (path == "/billing"), "identity on " + path);
                Require(route.Schemes.Single().Name == (path == "/billing" ? "BillingJwt" : "RealmJwt"),
                    "scheme on " + path);
            }
        }
    }

    private sealed record Observation(bool Fallback, Result Inspection, Dictionary<string, int> Status);

    public static async Task Run(bool write)
    {
        using var tokens = new Tokens();
        var cases = tokens.Cases();
        var rows = new List<Observation>();
        foreach (var fallback in new[] { false, true })
        {
            await using var app = new Sample(Tokens.Issuer, tokens.Keys, fallback);
            var report = await app.Inspect();
            VerifyReport(report, fallback);
            foreach (var result in report.Endpoints)
            {
                var path = result.Route.Endpoint[4..];
                var statuses = new Dictionary<string, int>();
                foreach (var (name, value) in cases)
                {
                    var status = await app.Send(path, value);
                    Require(status == Expected(path, fallback, name), $"{path} / {name} with fallback {fallback} returned {status}");
                    statuses.Add(name, status);
                }
                rows.Add(new(fallback, result, statuses));
            }
            Require(Json(await app.Inspect()) == Json(report), "stable discovery before and after requests");
        }
        var basis = rows.First(r => r.Inspection.Route.Endpoint == "GET /orders/list").Inspection.Route;
        var controls = await Controls.Run(basis, tokens.Keys);
        var total = rows.Sum(r => r.Status.Count);
        Require(total == 132 && controls.Length == 47, "matrix size");
        var reportJson = Json(new { requests = total, rows, controls });
        Require(!cases.Values.Any(t => t != null && reportJson.Contains(t, StringComparison.Ordinal)) &&
            !reportJson.Contains(Tokens.Issuer, StringComparison.Ordinal) && !reportJson.Contains("canary", StringComparison.Ordinal), "credential-free evidence");

        var md = new StringBuilder();
        void Line(string value = "") => md.AppendLine(value);
        Line("# POC-IAM01 · Zero-configuration authentication results");
        Line();
        Line("[Experiment](../README.md) · [Full observations](evidence.json) · [Sample app](../Sample.cs)");
        Line();
        Line($"All {total} statuses matched the fixture expectations. Configured describes the registered options. " +
            "Each status comes from a separate request through the middleware.");
        Line();
        Line("| Fallback | Route | Source | Selected scheme | Assessment | None | Orders | Billing | No staff claim |");
        Line("|---|---|---|---|---|---:|---:|---:|---:|");
        foreach (var row in rows)
        {
            var route = row.Inspection.Route;
            var scheme = route.Schemes.SingleOrDefault()?.Name ?? "—";
            var reason = row.Inspection.Findings.SingleOrDefault()?.Code;
            var status = row.Status;
            Line($"| {(row.Fallback ? "On" : "Off")} | `{route.Endpoint}` | {route.Policy} | {scheme} | " +
                $"{(reason == null ? "Configured" : $"Review ({reason})")} | {status["None"]} | {status["Orders"]} | " +
                $"{status["Billing"]} | {status["NoStaff"]} |");
        }
        Line();
        Line("Every protected route returned 401 for the other issuer, unrelated audience, missing audience, " +
            "missing expiry, expired token, future validity window and untrusted signing key. The raw status matrix includes these seven cases.");
        Line();
        Line("## Additional checks");
        Line();
        Line("| Case | Result | Evidence |");
        Line("|---|---|---|");
        foreach (var control in controls) Line($"| {control.Test} | {control.Verdict} | {control.Code} |");

        void Compare(string name, string content)
        {
            var path = Path.Combine("results", name);
            if (write) File.WriteAllText(path, content);
            Require(File.ReadAllText(path).ReplaceLineEndings("\n") == content, "snapshot " + name);
        }
        if (write) Directory.CreateDirectory("results");
        Compare("evidence.json", reportJson);
        Compare("outcomes.md", md.ToString().ReplaceLineEndings("\n"));
        Console.WriteLine($"Verified {total} HTTP requests and {controls.Length} controls without a policy file.");
    }
}
