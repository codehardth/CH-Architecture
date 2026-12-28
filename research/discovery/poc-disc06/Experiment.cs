using AuthorizationCoverage;
using Resolution;
using System.Text;
using System.Text.Json;
using Mq = Adapters;

namespace Study;

public static class Experiment
{
    private const string Web = "../../iam/poc-iam02/results/evidence.json";
    private const string Bus = "../poc-disc05/results/evidence.json";
    private static readonly DateOnly LastDay = new(2027, 3, 31);
    private static readonly Policy Defaults = new([], []);

    private sealed record Trace(string Source, string Pointer, string Scenario, string Subject,
        Finding Default, string[] Matching, string[] Selected, string? Expected, Finding Convention,
        Finding Effective, string? Approval);
    private sealed record SnapshotResult(string Scenario, Level Default, Level Convention, Level Effective, Audit[] Exceptions,
        Level DayAfter, Trace[] Rows);

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidDataException("Failed " + name);
    }

    private static SnapshotResult Resolve(string scenario, Input data, Policy rules, string file, string prefix)
    {
        var snapshot = Wire.Write(data);
        var baseline = Resolver.Run(data, Defaults, LastDay);
        var strict = Resolver.Run(data, rules with { Exceptions = [] }, LastDay);
        var current = Resolver.Run(data, rules, LastDay);
        var expired = Resolver.Run(data, rules, LastDay.AddDays(1));
        var reordered = Resolver.Run(data, new(rules.Conventions.Reverse().ToArray(),
            rules.Exceptions.Reverse().ToArray()), LastDay);
        Assert(Wire.Write(current) == Wire.Write(reordered) && snapshot == Wire.Write(data), "stable inputs and order");
        Assert(expired.Level == Level.Block && expired.Exceptions.Single().Status == "Expired" &&
            expired.Decisions.All(d => d.Applied == null && d.Result == d.BeforeException), "expiry");
        var rows = data.Facts.Select((fact, i) =>
        {
            var decision = current.Decisions[i];
            Assert(baseline.Decisions[i].Result == fact.Default && strict.Decisions[i].Result == decision.BeforeException,
                "independent layers");
            var key = fact.Target;
            var pointer = file == Web ? $"{prefix}/rows/{i}/route" : prefix + fact.Pointer;
            var label = file == Web ? $"{key.Method} {key.Path}" : $"{key.Service} / {key.Queue} / {key.Handler}";
            return new Trace(file, pointer, scenario, label, fact.Default, decision.Matching, decision.Selected,
                decision.Expected, decision.BeforeException, decision.Result, decision.Applied);
        }).ToArray();
        return new(scenario, baseline.Level, strict.Level, current.Level, current.Exceptions, expired.Level, rows);
    }

    private static SnapshotResult[] Http()
    {
        var policy = PolicyFile.Parse(File.ReadAllText("http.yaml"), Domain.Http);
        using var doc = JsonDocument.Parse(File.ReadAllText(Web), new JsonDocumentOptions { AllowDuplicateProperties = false });
        var runs = doc.RootElement.GetProperty("runs").EnumerateArray().ToArray();
        Assert(runs.Length == 3, "HTTP runs");
        return runs.Select((run, index) =>
        {
            var rows = run.GetProperty("rows").EnumerateArray().ToArray();
            Assert(rows.Length == 9, "HTTP coverage");
            // Only route observations enter the resolver. IAM02's recorded
            // decisions and HTTP statuses are independent oracle data.
            var snapshot = new Snapshot(rows.Select(r => Wire.Read<Evidence>(r.GetProperty("route").GetRawText())).ToArray(), []);
            var data = Capture.Http("shop", snapshot);
            var study = Resolve($"IAM02 run {index + 1}", data, policy, Web, $"/runs/{index}");
            for (var i = 0; i < rows.Length; i++)
            {
                var original = rows[i].GetProperty("default");
                var expected = rows[i].GetProperty("convention");
                var trace = study.Rows[i];
                var code = trace.Effective.Code == "ApprovedException" ? "ReviewedAnonymous" : trace.Effective.Code;
                var level = trace.Effective.Level == Level.Pass ? "Configured" : trace.Effective.Level.ToString();
                Assert(original.GetProperty("code").GetString() == trace.Default.Code &&
                    expected.GetProperty("expected").GetString() == trace.Expected &&
                    expected.GetProperty("verdict").GetString() == level &&
                    expected.GetProperty("code").GetString() == code, trace.Subject);
                if (trace.Subject == "POST /api/orders")
                    Assert(rows[i].GetProperty("status").GetProperty("Reader").GetInt32() == (index == 2 ? 403 : 200) &&
                        trace.Effective.Level == (index == 2 ? Level.Pass : Level.Block), "reader policy");
            }
            Assert(study.Exceptions.Single().Status == "Applied" &&
                study.Rows.Single(x => x.Approval != null).Subject == "GET /api/orders/status", "anonymous scope");
            return study;
        }).ToArray();
    }

    private static SnapshotResult[] Messaging()
    {
        var policy = PolicyFile.Parse(File.ReadAllText("messaging.yaml"), Domain.Messaging);
        var deployments = Wire.Read<Mq.Observation[]>(File.ReadAllText(Bus));
        Assert(deployments.Length == 17 && deployments.DistinctBy(x => (x.Engine, x.Scenario)).Count() == 17,
            "messaging deployments");
        return deployments.Select((sample, i) =>
        {
            var study = Resolve($"{sample.Engine} / {sample.Scenario}", Capture.Messaging(sample), policy, Bus, $"/{i}");
            var wolverine = sample.Engine == Mq.Engine.Wolverine;
            var row = study.Rows.Single(r => r.Subject.StartsWith("inventory /", StringComparison.Ordinal));
            var current = sample.Scenario switch
            {
                _ when !wolverine => "UnknownProcessing",
                "persistent inbox" => "ProcessingConfirmed",
                "moved queue" or "replaced handler" or "buffered" => "ProcessingMismatch",
                "baseline" or "changed publisher" or "moved exchange" or "fanout" or "temporary queue"
                    or "storage without inbox" => "ApprovedException",
                _ => throw new InvalidDataException("Unknown deployment")
            };
            var status = current == "ApprovedException" ? "Applied" :
                !wolverine || sample.Scenario is "moved queue" or "replaced handler" ? "Unused" : "Mismatch";
            Assert(row.Effective.Code == current && study.Exceptions.Single().Status == status, study.Scenario);
            Assert(row.Convention.Code == (current == "ApprovedException" ? "ProcessingMismatch" : current),
                "convention result");
            if (sample.Scenario == "fanout")
                Assert(study.Rows.Single(r => r != row).Selected is [Resolver.DefaultMessaging], "sibling queue");
            return study;
        }).ToArray();
    }

    public static void Run(bool write)
    {
        var http = Http();
        var mq = Messaging();
        var runs = http.Concat(mq).ToArray();
        var all = runs.SelectMany(r => r.Rows).ToArray();
        var report = new StringBuilder();
        report.AppendLine("# POC-DISC06 · Resolution results");
        report.AppendLine();
        report.AppendLine("[Method](../README.md) · [Traces](evidence.json) · [HTTP policy](../http.yaml) · [Messaging policy](../messaging.yaml)");
        report.AppendLine();
        report.AppendLine("Each column counts individual targets on 2027-03-31, the last valid UTC day. Snapshot findings and unused or stale exceptions are reported separately.");
        report.AppendLine();
        report.AppendLine("| Input | Layer | Pass | Review | Block |");
        report.AppendLine("|---|---|---:|---:|---:|");
        void Count(string label, SnapshotResult[] group, string layer, Func<Trace, Finding> select, int pass, int review, int block)
        {
            var findings = group.SelectMany(r => r.Rows).Select(select).ToArray();
            Assert(findings.Length == pass + review + block && findings.Count(f => f.Level == Level.Pass) == pass &&
                findings.Count(f => f.Level == Level.Review) == review && findings.Count(f => f.Level == Level.Block) == block,
                label + " " + layer);
            report.AppendLine($"| {label} | {layer} | {pass} | {review} | {block} |");
        }
        Count("IAM02", http, "Defaults", t => t.Default, 12, 15, 0);
        Count("IAM02", http, "Conventions", t => t.Convention, 7, 3, 17);
        Count("IAM02", http, "With exceptions", t => t.Effective, 10, 3, 14);
        Count("DISC05", mq, "Defaults", t => t.Default, 11, 8, 0);
        Count("DISC05", mq, "Conventions", t => t.Convention, 2, 8, 9);
        Count("DISC05", mq, "With exceptions", t => t.Effective, 8, 8, 3);
        report.AppendLine();
        report.AppendLine("An expired entry blocks the supplied policy even if its target has disappeared. The last column repeats each evaluation on 2027-04-01. The same two example exceptions are reused across independent snapshots.");
        report.AppendLine();
        report.AppendLine("| Snapshot | Defaults | Conventions | With exceptions | Exception state | Day after |");
        report.AppendLine("|---|---|---|---|---|---|");
        foreach (var run in runs)
            report.AppendLine($"| {run.Scenario} | {run.Default} | {run.Convention} | {run.Effective} | {run.Exceptions.Single().Status} | {run.DayAfter} |");
        Save("results/evidence.json", Wire.Write(new { asOf = LastDay, runs }), write);
        Save("results/outcomes.md", report.ToString().ReplaceLineEndings("\n"), write);
        Console.WriteLine($"Verified {all.Length} targets in {runs.Length} snapshots. {all.Count(r => r.Approval != null)} applications. All expired on the next day.");
    }

    private static void Save(string path, string value, bool write)
    {
        if (write) File.WriteAllText(path, value);
        else if (File.ReadAllText(path).ReplaceLineEndings("\n") != value)
            throw new InvalidDataException("Changed results in " + path);
    }
}
