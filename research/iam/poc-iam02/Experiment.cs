using AuthenticationBoundary;
using AuthorizationCoverage;
using AuthorizationCoverage.AspNetCore;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class Experiment
{
    private sealed record Row(Evidence Route, Decision Default, Decision Convention, Dictionary<string, int> Status);
    private sealed record RunResult(bool Fallback, bool Corrected, Row[] Rows);

    public static string Json<T>(T value) => JsonSerializer.Serialize(value, new JsonSerializerOptions
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    }).ReplaceLineEndings("\n") + "\n";

    public static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Failed " + name);
    }

    // Hand-written test oracle for the fixture. The adapter never reads these paths or profiles.
    private static int Expected(string endpoint, string profile, bool fallback, bool corrected)
    {
        if (endpoint == "GET /api/orders/status" || endpoint == "GET /api/info" && !fallback) return 200;
        if (profile == "Anonymous") return 401;
        var allowed = endpoint switch
        {
            "GET /api/orders" => profile == "Reader",
            "POST /api/orders" => profile == "Writer" || !corrected && profile == "Reader",
            "GET /api/invoices" => profile is "ManagerInvoice" or "AuditorInvoice",
            "POST /api/invoices" => profile == "RoleOnly",
            "GET /api/notes" => profile is not ("Signed" or "Manager" or "RoleOnly"),
            "GET /api/reports" or "GET /api/info" => true,
            "GET /api/other" => false,
            _ => throw new InvalidOperationException("Unexpected endpoint")
        };
        return allowed ? 200 : 403;
    }

    private static void VerifyRow(Row row, bool fallback, bool corrected)
    {
        var (baseline, convention) = row.Route.Endpoint switch
        {
            "GET /api/orders" or "GET /api/invoices" => ("RestrictionObserved", "PermissionRequired"),
            "POST /api/orders" => ("RestrictionObserved", corrected ? "PermissionRequired" : "PermissionIsOptional"),
            "POST /api/invoices" => ("RestrictionObserved", "PermissionNotRequired"),
            "GET /api/notes" => ("PermissionPresenceOnly", "PermissionNotRequired"),
            "GET /api/orders/status" => ("AllowAnonymous", "ReviewedAnonymous"),
            "GET /api/other" => ("UnmodelledRequirement", "UnmodelledRequirement"),
            "GET /api/info" when !fallback => ("NoPolicy", "NoPolicy"),
            "GET /api/reports" or "GET /api/info" => ("AuthenticatedOnly", "PermissionNotRequired"),
            _ => throw new InvalidOperationException("Unexpected route")
        };
        var expected = convention switch
        {
            "UnmodelledRequirement" => Verdict.Review,
            "ReviewedAnonymous" or "PermissionRequired" => Verdict.Configured,
            _ => Verdict.Block
        };
        Require(row.Default.Code == baseline && row.Default.Verdict ==
            (baseline == "RestrictionObserved" ? Verdict.Configured : Verdict.Review), "baseline " + row.Route.Endpoint);
        Require(row.Convention.Code == convention && row.Convention.Verdict == expected, "rule " + row.Route.Endpoint);
    }

    public static async Task Run(bool write)
    {
        var yaml = File.ReadAllText("conventions.example.yaml").ReplaceLineEndings("\n");
        var rules = ConventionFile.Parse(yaml, new DateOnly(2026, 12, 28));
        using var keys = new Profiles();
        var callers = keys.Issue();
        var runs = new List<RunResult>();
        Snapshot? first = null;
        foreach (var (fallback, corrected) in new[] { (false, false), (true, false), (true, true) })
        {
            await using var app = new Sample(Profiles.Issuer, keys.Keys, fallback, corrected);
            var snapshot = await app.Discover();
            first ??= snapshot;
            var before = Json(snapshot);
            var baseline = Coverage.Evaluate(snapshot);
            var convention = Coverage.Evaluate(snapshot, rules);
            Require(baseline.Verdict == Verdict.Review && convention.Verdict == Verdict.Block, "overall assessment");
            Require(snapshot.Endpoints.Length == 9 && snapshot.Endpoints.Select(e => e.Endpoint).Distinct().Count() == 9,
                "complete method inventory");
            var rows = new List<Row>();
            foreach (var e in snapshot.Endpoints)
            {
                var observations = new Dictionary<string, int>();
                foreach (var (profile, token) in callers)
                {
                    var status = await app.Send(e.Method, e.Path, token);
                    Require(status == Expected(e.Endpoint, profile, fallback, corrected), $"{e.Endpoint} {profile} {status}");
                    observations.Add(profile, status);
                }
                var row = new Row(e, baseline.Endpoints.Single(d => d.Endpoint == e.Endpoint),
                    convention.Endpoints.Single(d => d.Endpoint == e.Endpoint), observations);
                VerifyRow(row, fallback, corrected);
                rows.Add(row);
            }
            Require(before == Json(snapshot) && before == Json(await app.Discover()), "stable discovery");
            runs.Add(new(fallback, corrected, rows.ToArray()));
        }
        var original = runs[1].Rows.Single(r => r.Route.Endpoint == "POST /api/orders");
        var correctedRow = runs[2].Rows.Single(r => r.Route.Endpoint == "POST /api/orders");
        Require(original.Route.Policies is ["order.write"] && correctedRow.Route.Policies is ["order.write"] &&
            original.Status["Reader"] == 200 && correctedRow.Status["Reader"] == 403, "unchanged policy name");
        var controls = await Controls.Run(first!, rules, yaml, keys.Keys, callers["Reader"]);
        var requests = runs.SelectMany(r => r.Rows).Sum(r => r.Status.Count);
        var evidence = Json(new { requests, rules.AsOf, runs, controls });
        Require(requests == 297 && !callers.Values.Any(t => t != null && evidence.Contains(t, StringComparison.Ordinal)),
            "request count and token redaction");
        var doc = new StringBuilder();
        void Line(string text = "") => doc.AppendLine(text);
        Line("# POC-IAM02 · Endpoint authorization results");
        Line();
        Line("[Experiment](../README.md) · [Evidence](evidence.json) · [Optional rules](../conventions.example.yaml)");
        Line();
        Line($"All {requests} HTTP requests matched the fixture oracle. The table shows fallback enabled before the correction.");
        Line("Both assessments use the same observations. A rule changes the report only. It never edits ASP.NET Core policies.");
        Line();
        Line("| Method and route | Without YAML | Expected permission | With conventions | Reader | Writer |");
        Line("|---|---|---|---|---:|---:|");
        foreach (var r in runs[1].Rows)
            Line($"| `{r.Route.Endpoint}` | {r.Default.Code} | {r.Convention.Expected} | {r.Convention.Verdict} ({r.Convention.Code}) | {r.Status["Reader"]} | {r.Status["Writer"]} |");
        Line();
        Line($"Changing the requirement behind `order.write` changed the reader's POST from {original.Status["Reader"]} to {correctedRow.Status["Reader"]}. The writer still received {correctedRow.Status["Writer"]}.");
        Line();
        Line("## Controls");
        Line();
        Line("| Test | Observed result |");
        Line("|---|---|");
        foreach (var c in controls) Line($"| {c.Name} | {c.Outcome} |");
        void SnapshotFile(string name, string content)
        {
            var file = Path.Combine("results", name);
            if (write) File.WriteAllText(file, content);
            Require(File.ReadAllText(file).ReplaceLineEndings("\n") == content, "snapshot " + name);
        }
        if (write) Directory.CreateDirectory("results");
        SnapshotFile("evidence.json", evidence);
        SnapshotFile("outcomes.md", doc.ToString().ReplaceLineEndings("\n"));
        Console.WriteLine($"Verified {requests} HTTP requests and {controls.Length} controls.");
    }
}
