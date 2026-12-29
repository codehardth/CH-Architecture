using System.Security.Cryptography;
using System.Text.Json;
using Architecture.Policy;
using Architecture.Reader;
using YamlDotNet.Core;

namespace ChArch;

internal sealed record Readiness(string Framework, string Assembly, string[] References, bool PolicyPresent,
    bool AnalyzerInstalled, string AnalyzerVersion, string Profile, string Unresolved);
internal sealed record FindingGroup(string Rule, string Severity, string Category, int Count)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => Name(Rule, Category);
    internal static string Name(string rule, string category) => category == "" || category == rule ? rule : $"{rule} · {category}";
    // Count the parts only when one entry holds more than one kind.
    internal static string Kinds(Baseline.ReviewRow row) => row.Categories is [var one] ? one.Category
        : string.Join(", ", row.Categories.Select(c => $"{c.Count} {c.Category}"));
}
internal sealed record AdoptionReport(string Project, string Policy, Readiness Assessment, string Status, int Exit,
    string[] Covered, FindingGroup[] Groups, ExceptionEvidence[] Exceptions, DiscoveryReport Discovery,
    PolicyImpact? Impact, Baseline.Preview Baseline, string[] NextSteps, string GateCommand)
{
    public string Schema => "ch.architecture/adoption/1";
    public string Operation => "adopt";
}

internal static class Adoption
{
    private sealed record Options(string Project, string? Policy, string Baseline, string[] Selected, string? Approval);

    private static Options Parse(string[] args, ref string format)
    {
        string? project = null, policy = null, baseline = null, approval = null;
        var selected = new SortedSet<string>(StringComparer.Ordinal);
        var usage = new Problem("CLI001", "Use adopt --project Domain.csproj [--policy path.yaml] [--baseline path.json] " +
            "[--entity Namespace.Type ... | --approve-baseline <preview-sha256>] [--format text|json|html].");
        var formatted = false;
        for (var i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith('-')) throw usage;
            var value = args[i + 1];
            switch (args[i])
            {
                case "--project" when project == null: project = value; break;
                case "--policy" when policy == null: policy = value; break;
                case "--baseline" when baseline == null: baseline = value; break;
                case "--entity" when selected.Add(value): break;
                case "--approve-baseline" when approval == null: approval = value; break;
                case "--format" when !formatted && value is "text" or "json" or "html":
                    format = value; formatted = true; break;
                default: throw usage;
            }
        }
        if (project == null || approval != null && selected.Count != 0) throw usage;
        return new(Configuration.Project(project), policy, baseline ?? "architecture.baseline.json", [.. selected], approval);
    }

    internal static async Task<int> Run(string[] args)
    {
        var format = "text";
        for (var i = 1; i + 1 < args.Length; i += 2)
            if (args[i] == "--format" && args[i + 1] is "json" or "html") { format = args[i + 1]; break; }
        try
        {
            var report = await Scan(Parse(args, ref format));
            if (format == "text") Print(report);
            else
            {
                var json = JsonSerializer.Serialize(report, JsonSerializerOptions.Web);
                if (format == "html") AdoptionHtml.Write(Console.Out, report, json);
                else Console.WriteLine(json);
            }
            return report.Exit;
        }
        catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException or SpecError or YamlException
            or ExpiredPermissions or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException
            or System.Xml.XmlException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            Diagnostic[] issues = e switch
            {
                Problem { Diagnostics.Length: > 0 } p => p.Diagnostics,
                ExpiredPermissions expired => expired.Issues,
                SpecError error => [new(error.Code, "error", $"{error.Path} line {error.At.Line} · {error.Message}")],
                _ => [new(e is Problem p ? p.Code : "ADOPT001", "error", e.Message)]
            };
            var errorReport = new Report("check-failed", 2, null, [], issues, Operation: "adopt");
            errorReport.Print(format);
            return 2;
        }
    }

    private static async Task<AdoptionReport> Scan(Options options)
    {
        var (project, selectedPolicy, path, selected, approve) = options;
        var policyFile = selectedPolicy ?? Configuration.FileName;
        var present = selectedPolicy != null || File.Exists(policyFile);
        if (!present) Configuration.PolicyPath(policyFile, creating: true);
        var original = File.ReadAllBytes(project);
        Node? root = null;
        byte[] bytes = [];
        Policy policy;
        if (present)
        {
            (root, bytes) = Configuration.Document(policyFile);
            policy = Configuration.Core(root, policyFile);
            if (policy.Project != project) throw new Problem("ADOPT001", "Select the fcis-core policy for this project.");
            Exceptions.RequireCurrent(policy.Permissions, DateOnly.FromDateTime(DateTime.UtcNow), policyFile);
        }
        else
        {
            if (selected.Length != 0) throw new Problem("ADOPT001", "Initialize the policy before selecting entities.");
            policy = new(project, Unresolved.Review, [], [], policyFile, null, []);
        }
        var exists = File.Exists(path);
        var snapshot = Baseline.Open(path, exists ? "diff" : "create");
        if (!present && exists) throw new Problem("ADOPT001", "Select the original policy before comparing a baseline.");
        var installed = await Configuration.HasReference(project);
        var ready = present && installed;
        if (approve != null && (!ready || exists))
            throw new Problem("ADOPT002", "Approval requires an initialized project and a new baseline path.");

        var canCreate = ready && !exists && selected.Length == 0;
        var build = await Compiler.Assess(policy, root == null ? [] : DiscoveryPolicy.Markers(root), !installed, canCreate, selected);
        var inventory = build.Inventory!;
        var scan = Adapter.Evaluate(policy, build.Receipt, build.Receipt.Rules);
        scan = Exceptions.Apply(scan, policy.Permissions, policy.Unresolved);
        if (scan.Exit == 2) throw new Problem("ADOPT001", "Incomplete initial scan.");
        var discovery = DiscoveryCommand.Review(project, present ? policyFile : null, root, policy, bytes, selected, inventory,
            build.Receipt.References!.Paths, null);
        PolicyImpact? impact = null;
        if (discovery.Proposal is { } proposal)
        {
            var proposed = Configuration.Core(Node.Parse(proposal.After.TrimStart('\uFEFF')), policyFile);
            var projected = Exceptions.Apply(Adapter.Evaluate(proposed, build.Receipt, build.Receipt.Rules), proposed.Permissions, proposed.Unresolved);
            impact = PolicyImpact.Compare(scan, projected, selected, policy.Unresolved);
        }
        var assessment = new Readiness(build.Framework, inventory.Assembly, build.Receipt.References!.Paths,
            present, installed, Configuration.Version, scan.Purity?.Profile ?? "strict", policy.Unresolved == Unresolved.Block ? "block" : "review");
        var context = canCreate ? Baseline.Digest(Configuration.Version,
            Convert.ToHexStringLower(SHA256.HashData(original)), Convert.ToHexStringLower(SHA256.HashData(bytes)),
            JsonSerializer.Serialize(assessment), inventory.SourceDigest, build.Inputs!) : null;
        var preview = snapshot.Review(scan, policyFile, context);
        Report? verified = null;
        if (approve != null)
        {
            if (preview.Approval != approve)
                throw new Problem("ADOPT002", "Stale baseline approval. Review the current preview again.");
            // A consumer may customize its normal build differently from the discovery build.
            // Never persist a snapshot that the ordinary baseline command would not reproduce.
            verified = await Adapter.Check(policy, bytes, baseline: true, expectedInputs: build.Inputs);
            if (verified.Exit == 2)
                throw new Problem("ADOPT002", "The ordinary baseline scan failed. Run ch-arch check.", verified.Diagnostics);
            verified = Exceptions.Apply(verified, policy.Permissions, policy.Unresolved);
        }
        if (!original.SequenceEqual(File.ReadAllBytes(Configuration.Project(project))) ||
            (present ? !bytes.SequenceEqual(Configuration.Document(policyFile).Bytes) : File.Exists(policyFile)))
            throw new Problem("ADOPT001", "Project or policy changed during adoption. Scan again.");
        if (verified != null) preview = snapshot.CreateVerified(policyFile, scan, verified, preview);
        var groups = preview.Changes.SelectMany(c => c.Categories, (c, part) => (c.Key.Rule, c.Key.Severity, part.Category, part.Count))
            .GroupBy(c => (c.Rule, c.Severity, c.Category))
            .Select(g => new FindingGroup(g.Key.Rule, g.Key.Severity, g.Key.Category, g.Sum(c => c.Count)))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Rule, StringComparer.Ordinal).ThenBy(g => g.Category, StringComparer.Ordinal);
        var policyArg = selectedPolicy == null ? "" : " --policy " + Quote(policyFile);
        var gate = "ch-arch gate --base \"$BASE_SHA\" --head \"$HEAD_SHA\"" + policyArg;
        return new(project, policyFile, assessment, scan.Status, scan.Exit, scan.Covered, [.. groups], scan.Exceptions ?? [],
            discovery, impact, preview, Steps(options, assessment, discovery.Proposal, preview, policyArg), gate);
    }

    // Generated examples target a POSIX shell. Paths are data, including quotes and command substitutions.
    private static string Quote(string value) => "'" + value.Replace("'", "'\"'\"'") + "'";

    private static string[] Steps(Options options, Readiness state, Proposal? proposal, Baseline.Preview baseline, string policyArg)
    {
        var steps = new List<string>();
        var args = " --project " + Quote(options.Project) + policyArg;
        var dest = " --baseline " + Quote(options.Baseline);
        if (!state.AnalyzerInstalled || !state.PolicyPresent)
            steps.Add(options.Policy == null || options.Policy == Configuration.FileName
                ? "Review setup and run ch-arch init --template fcis --project " + Quote(options.Project)
                : $"Add CH.Architecture.Purity [{Configuration.Version}] with PrivateAssets=all to the selected project.");
        if (proposal != null)
        {
            var names = string.Concat(options.Selected.Select(t => " --entity " + Quote(t)));
            steps.Add("Review the pragmatic policy diff. To accept, run ch-arch discover" + args + names + " --approve " + proposal.Approval);
            steps.Add("After any policy change, run ch-arch check" + policyArg + " and preview the baseline again.");
        }
        if (baseline.Written) steps.Add("Review and commit the project, policy and new baseline together.");
        else if (baseline.Mode == "compare")
            steps.Add("Review additions separately. Run ch-arch baseline diff" + policyArg + dest);
        else if (baseline.Approval != null)
            steps.Add("Only after reviewing every finding, run ch-arch adopt" + args + dest + " --approve-baseline " + baseline.Approval);
        else steps.Add("Run ch-arch adopt" + args + dest + " after setup and entity review.");
        steps.Add("Commit setup first. In CI, fetch both commits and set BASE_SHA and HEAD_SHA to their full Git hashes. Gate compares commits independently of the baseline.");
        return [.. steps];
    }

    private static void Print(AdoptionReport r)
    {
        var a = r.Assessment;
        Console.WriteLine($"{r.Project} · {a.Framework} · {a.Profile} · {r.Status} · exit {r.Exit}");
        Console.WriteLine($"Policy {r.Policy} ({(a.PolicyPresent ? "configured" : "missing")}) · analyzer {a.AnalyzerVersion} ({(a.AnalyzerInstalled ? "installed" : "temporary")})");
        foreach (var reference in a.References) Console.WriteLine($"  reference · {reference}");
        foreach (var g in r.Groups) Console.WriteLine($"{g.Count} × {g.Label} · {g.Severity}");
        foreach (var e in r.Exceptions) Console.WriteLine($"exception · {e}");
        foreach (var t in r.Discovery.Entities)
        {
            Console.WriteLine($"{t.Type} · {t.Classification} ({t.Score}) · {t.RootStatus} · {(t.Configured ? "configured" : t.Selectable ? "selectable" : "evidence only")}");
            if (t.Review != null) Console.WriteLine($"  review · {t.Review}");
        }
        if (r.Discovery.Proposal is { } change)
        {
            Console.WriteLine("Current policy scanned. Pragmatic makes ordinary builds advisory. Enforce with ch-arch check.");
            var i = r.Impact!;
            foreach (var (name, v) in new[] { ("current", i.Current), ("proposed", i.Proposed) })
                Console.WriteLine($"{name} · {v.Profile} · {v.Status} · {v.Blocking} blocking · {v.Review} review · {v.Unresolved} unresolved");
            Console.WriteLine($"{i.Changes.Length} changed severity · {i.Added.Length} added · {i.Removed.Length} removed · {i.Unchanged} unchanged");
            foreach (var e in i.Entities)
            {
                Console.WriteLine($"{e.Type} · {e.ToReview} to review{(e.Removed > 0 ? $" · {e.Removed} removed" : "")}");
                foreach (var left in e.Remaining) Console.WriteLine($"  still {left.Severity} · {left.Count} × {left.Rule} · {left.Category}");
            }
            foreach (var c in i.Changes)
                Console.WriteLine($"  {c.Current.File}({c.Current.Line}) {c.Current.Rule} {c.Current.Severity} → {c.Proposed.Rule} {c.Proposed.Severity} · {c.Reason}");
            foreach (var (sign, rows) in new[] { ("+", i.Added), ("-", i.Removed) })
                foreach (var f in rows) Console.WriteLine($"  {sign} {f.File}({f.Line}) {f.Rule} {f.Severity} · {f.Message}");
            Console.WriteLine(change.Diff);
        }
        else if (r.Discovery.Entities.Any(t => t.Selectable))
            Console.WriteLine("After setup, use --entity with a selectable name to preview a policy change.");
        var b = r.Baseline;
        Console.WriteLine($"{b.Path} · {(b.Written ? "created" : "read only")} · {b.Pending} pending · {b.Total.Existing} existing · {b.Total.Added} added · {b.Total.Resolved} resolved");
        foreach (var c in b.Changes)
            Console.WriteLine($"  {c.File ?? c.Key.File}({c.Line}) {FindingGroup.Name(c.Key.Rule, FindingGroup.Kinds(c))} {c.Key.Subject} · {c.Pending} pending · {c.Existing} existing · +{c.Added} -{c.Resolved} {c.Message}");
        foreach (var step in r.NextSteps) Console.WriteLine(step);
        Console.WriteLine(r.GateCommand);
    }
}
