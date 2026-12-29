using ChArch;
using Architecture.Reader;
using YamlDotNet.Core;

const string help = """
    ch-arch init --template fcis [--project path/to/Core.csproj]
    ch-arch init --template solution --solution path/to/App.slnx [--policy path/to/solution.yaml]
    ch-arch schema
    ch-arch validate [--policy path/to/policy.yaml] [--format text|json|sarif|html]
    ch-arch check [--policy path/to/policy.yaml] [--format text|json|sarif|html]
    ch-arch gate --base <commit-sha> [--head <commit-sha>] [--policy path/to/policy.yaml] [--format text|json|sarif|html]
    check, gate and baseline diff also accept --format llm [--include-warnings] [--max-items 1..100].
    gate --guardrails reviews protected changes. Repeat --protect path for custom files.
    Use --format html > report.html to save an offline report with downloadable JSON.
    gate compares the committed HEAD, or --head, with its merge base with --base and reports added findings only.
    gate returns at least 3 when the policy differs between the two commits.
    ch-arch baseline create|diff|update [--policy path/to/policy.yaml] [--baseline path.json] [--format text|json]
    baseline defaults to architecture.baseline.json. Only update accepts --accept-new.
    baseline exits 1 for additions on diff or an update refused because of additions, 2 for failures.
    ch-arch adopt --project path/to/Domain.csproj [--policy architecture.yaml] [--baseline path.json]
        [--entity Namespace.Type ... | --approve-baseline <preview-sha256>] [--format text|json|html]
    adopt previews the current scan and first baseline. Approval creates a new snapshot only.
    ch-arch discover --project path/to/Domain.csproj [--policy architecture.yaml] [--format text|json|html]
        [--entity Namespace.Type ...] [--approve <preview-sha256>]
    discover builds a trusted project. Only --approve with a matching preview updates an existing policy.
    ch-arch dashboard --input team.json [--format html|json]
    dashboard reads team reports or analyzer accuracy measurements. The default output is offline HTML.
    ch-arch --version
    schema writes the bundled JSON Schema to stdout.
    validate reads the policy and checks project paths without running MSBuild.
    Run in a trusted repository root. The default policy is architecture.yaml.
    fcis-core checks FC012 and FC012U. Set dependencies.allowProjects to also check AR004.
    solution checks direct Release project references (AR004) and cycles (AR002).
    Exit codes: 0 pass, 1 block, 2 check-failed, 3 review.
    """;

if (args is ["--adapter", var file] && Console.IsInputRedirected) return await Adapter.Serve(file, false);
if (args is ["--adapter", var path, "--baseline"] && Console.IsInputRedirected) return await Adapter.Serve(path, true);
if (args is ["--adapter", var source, "--baseline", "--verify-inputs", var digest] && Console.IsInputRedirected)
    return await Adapter.Serve(source, true, digest);
if (args is ["--version"]) { Console.WriteLine(Configuration.Version); return 0; }
if (args is ["--help"] or ["-h"]) { Console.WriteLine(help); return 0; }
if (args is ["adopt", ..]) return await Adoption.Run(args);
if (args is ["discover", ..]) return await DiscoveryCommand.Run(args);
if (args is ["dashboard", ..]) return Dashboard.Run(args);
var gate = args is ["gate", ..];
var baseline = args is ["baseline", ..];
var validating = args is ["validate", ..];
string? selectedPolicy = null;
// Read the format first, so that a usage error is still reported in the requested form.
var format = "text";
for (var i = 1; i + 1 < args.Length && args[0] is "check" or "validate" or "baseline" or "gate"; i++)
    if (args[i] == "--format" && args[i + 1] is "text" or "json" or "sarif" or "html" or "llm") { format = args[i + 1]; break; }
var agent = new AgentReport();
Report report;
try
{
    if (args is ["schema"])
    {
        using var schema = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "schemas", "architecture.v1.schema.json"));
        schema.CopyTo(Console.OpenStandardOutput());
        return 0;
    }
    if (args is ["init", "--template", "solution", "--solution", _] or
        ["init", "--template", "solution", "--solution", _, "--policy", _])
    {
        // Errors must name the policy that init reads, not the default one.
        if (args.Length == 7) selectedPolicy = args[6];
        var output = selectedPolicy ?? Configuration.FileName;
        await SolutionPolicy.Init(args[4], output);
        Console.WriteLine($"Configured {args[4]} with {output}. Review allowProjects before checking.");
        return 0;
    }
    if (args is ["init", "--template", "fcis"] or ["init", "--template", "fcis", "--project", _])
    {
        var project = await Configuration.Init(args.Length == 5 ? args[4] : null);
        Console.WriteLine($"Configured {project} with architecture.yaml. Run ch-arch check.");
        return 0;
    }
    if (baseline ? args is not ["baseline", "create" or "diff" or "update", ..] : !gate && !validating && args is not ["check", ..])
        throw new Problem("CLI001", help);
    string? basis = null, head = null;
    string? destination = null;
    var acceptNew = false;
    var formatted = false;
    var limited = false;
    var guardrails = false;
    var protect = new HashSet<string>(StringComparer.Ordinal);
    if (format == "llm" && args is not (["check" or "gate", ..] or ["baseline", "diff", ..]))
        throw new Problem("CLI001", "LLM output requires check, gate or baseline diff.");
    for (var i = baseline ? 2 : 1; i < args.Length; i++)
    {
        if (gate && args[i] == "--guardrails" && !guardrails)
        {
            guardrails = true;
            continue;
        }
        if (format == "llm" && args[i] == "--include-warnings" && !agent.IncludeWarnings)
        {
            agent = agent with { IncludeWarnings = true };
            continue;
        }
        if (baseline && args[1] == "update" && args[i] == "--accept-new" && !acceptNew)
        {
            acceptNew = true;
            continue;
        }
        if (i + 1 == args.Length) throw new Problem("CLI001", help);
        var value = args[i + 1];
        if (args[i] == "--format" && !formatted && value is "text" or "json" or "sarif" or "html" or "llm")
            formatted = true;
        else if (format == "llm" && args[i] == "--max-items" && !limited &&
            int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out var limit) && limit is >= 1 and <= 100)
        {
            limited = true;
            agent = agent with { Limit = limit };
        }
        else if (gate && args[i] == "--protect" && Guardrails.ValidPath(value) && protect.Add(value)) { }
        else if (args[i] == "--policy" && selectedPolicy == null && !value.StartsWith('-'))
            selectedPolicy = value;
        else if (gate && args[i] == "--base" && basis == null) basis = value;
        else if (gate && args[i] == "--head" && head == null) head = value;
        else if (baseline && args[i] == "--baseline" && destination == null && !value.StartsWith('-'))
            destination = value;
        else throw new Problem("CLI001", help);
        i++;
    }
    if (baseline && format is ("sarif" or "html")) throw new Problem("CLI001", help);
    var today = DateOnly.FromDateTime(DateTime.UtcNow);
    var fileName = selectedPolicy ?? Configuration.FileName;
    if (gate)
    {
        if (basis == null || !guardrails && protect.Count != 0) throw new Problem("CLI001", help);
        report = await Gate.Run(basis, head, fileName, today, guardrails ? protect : null);
    }
    else
    {
        var (root, bytes) = Configuration.Document(fileName);
        var snapshot = baseline ? Baseline.Open(destination ?? "architecture.baseline.json", args[1]) : null;
        if (Configuration.IsSolution(root))
        {
            var solution = await SolutionPolicy.Read(root);
            Exceptions.RequireCurrent(solution.Permissions, today, fileName);
            report = validating ? new Report("pass", 0, null, [], [], Solution: solution.FileName)
                : await SolutionCheck.Run(solution, baseline);
            report = Exceptions.Apply(report, solution.Permissions, Architecture.Policy.Unresolved.Block, validating);
        }
        else
        {
            var policy = Configuration.Core(root, fileName);
            Exceptions.RequireCurrent(policy.Permissions, today, fileName);
            var identities = baseline || policy.Permissions.Any(p => p.Key.Rule != "AR004");
            report = validating ? new Report("pass", 0, policy.Project, [], []) : await Adapter.Check(policy, bytes, identities);
            report = Exceptions.Apply(report, policy.Permissions, policy.Unresolved, validating);
        }
        if (snapshot != null && report.Exit != 2)
        {
            if (!bytes.SequenceEqual(File.ReadAllBytes(fileName))) throw new Problem("AR006", "Policy changed during scan.");
            if (format == "llm") return snapshot.PrintDiff(report, fileName, agent);
            return snapshot.Finish(report, fileName, acceptNew, format);
        }
    }
}
catch (ExpiredPermissions e) { report = new("check-failed", 2, null, [], e.Issues); }
catch (SpecError e)
{
    report = Report.Failure(new(e.Code, "error", e.Path + " · " + e.Message,
        selectedPolicy ?? Configuration.FileName, (int)e.At.Line, (int)e.At.Column));
}
catch (YamlException e)
{
    report = Report.Failure(new("SPEC001", "error", "Invalid YAML", selectedPolicy ?? Configuration.FileName,
        (int)e.Start.Line, (int)e.Start.Column));
}
catch (Problem e) { report = Report.Failure(new(e.Code, "error", e.Message)); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or
    ArgumentException or InvalidOperationException or NotSupportedException)
{
    report = Report.Failure(new("CLI003", "error", e.Message));
}
if (validating)
    report = report with { Operation = "validate", Policy = selectedPolicy ?? Configuration.FileName };
else if (selectedPolicy != null) report = report with { Policy = selectedPolicy };
if (gate) report = report with { Operation = "gate", Policy = selectedPolicy ?? Configuration.FileName };
if (baseline) report = report with { Operation = "baseline" };
if (format == "llm") agent.Print(report);
else report.Print(format);
return report.Exit;
