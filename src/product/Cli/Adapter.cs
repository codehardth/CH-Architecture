using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Architecture.Plugins;
using Architecture.Policy;

namespace ChArch;

internal static class Adapter
{
    private const string Name = "ch.purity";
    // Room for about 80,000 findings with short paths. The parent holds the whole reply in memory, so it stays bounded.
    private const int Limit = 16 * 1024 * 1024;
    // A baseline scan also carries the member and digest of each finding, so it needs more room for the same list.
    private const int BaselineLimit = 64 * 1024 * 1024;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // Validate the original build receipt before projecting it into the CLI policy report.
    private static Diagnostic Apply(Policy policy, Diagnostic d) =>
        d is { Id: "FC012", Severity: "error", SelfType: string name } && policy.ReviewEntities.Any(e => e.Name == name)
            ? d with { Id = "FC012M", Severity = "warning",
                Message = $"Review direct state change in {name}. Check ownership and invariants." }
            : d;

    // A misspelled or renamed entity would otherwise look like a policy that does nothing.
    private static IEnumerable<Diagnostic> Unknown(Policy policy, Receipt receipt) =>
        from u in receipt.Unmatched
        let entity = policy.ReviewEntities.Single(e => e.Name == u.Name)
        orderby entity.Line, entity.Column
        select new Diagnostic("SPEC007", "warning", $"{u.Name} has no effect, {u.Reason}.",
            policy.PolicyFile, entity.Line, entity.Column, Anchor: new(u.Name, Baseline.Digest(u.Reason)));

    // One entry per generator that the policy has not accepted. Its warning follows the unresolved setting.
    private static Diagnostic[] Findings(Policy policy, Receipt receipt) => [.. Unknown(policy, receipt),
        .. receipt.Diagnostics.Select(d => Apply(policy, d)),
        .. receipt.Generators.Where(g => !policy.AcceptedGenerators.Contains(g.Name)).Select(g => g.First with
        {
            Message = $"{g.Name} generated code with {g.Findings} findings, {g.Forbidden} of them forbidden operations. " +
                $"Review it, then add {g.Name} to acceptedGenerators. First: {g.First.Message}"
        })];

    private static IEnumerable<Diagnostic> Dependencies(Policy policy, Receipt receipt)
    {
        if (policy.AllowedProjects == null) yield break;
        var allowed = policy.AllowedProjects.ToImmutableArray();
        foreach (var path in receipt.References!.Paths)
            if (!Engine.AllowsProject(allowed, path))
                yield return new("AR004", "error", $"Project reference to {path} is prohibited. " +
                    "Remove the reference or review dependencies.allowProjects.", policy.Project, Anchor: new(path));
    }

    internal static (string Status, int Exit) Decide(Unresolved mode, Diagnostic[] findings) =>
        Describe(Engine.DecideFindings(mode, [.. findings.Select(d => new Finding(d.Id, d.Severity))]));

    internal static (string Status, int Exit) Describe(Decision decision) => decision switch
    {
        Pass => ("pass", 0), Review => ("review", 3), Block => ("block", 1), CheckFailed => ("check-failed", 2)
    };

    private static byte[] Encode(object reply) => JsonSerializer.SerializeToUtf8Bytes(reply, JsonSerializerOptions.Web);

    // Run as a built-in ch.analyzer/1 child. No executable is selected by YAML.
    public static async Task<int> Serve(string policyFile, bool baseline, string? expectedInputs = null)
    {
        var request = JsonSerializer.Deserialize<Request>(Console.In.ReadToEnd(), JsonSerializerOptions.Web)!;
        if (request is not { Protocol: "ch.analyzer/1", Plugin: Name, Slot: "purity" }) return 2;
        var reply = new Dictionary<string, object>
        {
            ["protocol"] = request.Protocol, ["plugin"] = Name, ["operation"] = request.Operation,
            ["id"] = request.Id, ["slot"] = request.Slot, ["manifestSha256"] = request.ManifestSha256
        };
        int exit = 0;
        if (request.Operation == "describe") reply["capabilities"] = Compiler.Required;
        else if (request.Operation == "check")
        {
            try
            {
                var (policy, bytes) = Configuration.Read(policyFile);
                if (Hash(bytes) != request.ManifestSha256) throw new Problem("AR006", "Policy changed during scan.");
                var receipt = await Compiler.Build(policy, baseline, expectedInputs);
                var decision = Decide(policy.Unresolved, Findings(policy, receipt));
                exit = decision.Exit;
                reply["status"] = decision.Status;
                reply["covered"] = receipt.Rules;
                var limit = baseline ? BaselineLimit : Limit;
                bool Fits(Receipt candidate)
                {
                    reply["evidence"] = candidate;
                    if (Encode(reply).Length <= limit) return true;
                    // Optional advice must not force grouping or invalidate a baseline. Give up the names of
                    // writes first, because they are the most common and carry no advice.
                    foreach (var optional in new Func<FindingSite, bool>[] { s => s.IsWrite, _ => true })
                    {
                        if (!candidate.Diagnostics.Any(d => d.Site is { } site && optional(site))) continue;
                        candidate = candidate with
                        {
                            Diagnostics = [.. candidate.Diagnostics.Select(d =>
                                d.Site is { } site && optional(site) ? d with { Site = null } : d)]
                        };
                        reply["evidence"] = candidate;
                        if (Encode(reply).Length <= limit) return true;
                    }
                    return false;
                }
                if (!Fits(receipt) && !Fits(receipt.Summarize()))
                    throw new Problem("AR006", "Too many findings to report. " + string.Join(" and ", receipt.Diagnostics.CountBy(d => d.Id)
                        .Select(c => $"{c.Value} {c.Key}")) + $" in {receipt.Diagnostics.Select(d => d.File).Distinct().Count()} files.");
            }
            catch (Exception e)
            {
                exit = 2;
                reply["status"] = "check-failed";
                reply["covered"] = Array.Empty<string>();
                reply["evidence"] = new
                {
                    error = e is Problem ? e.Message : "Invalid compiler evidence or build failure.",
                    diagnostics = (e as Problem)?.Diagnostics ?? []
                };
            }
        }
        else return 2;
        using var output = Console.OpenStandardOutput();
        output.Write(Encode(reply));
        return exit;
    }

    public static async Task<Report> Check(Policy policy, byte[] bytes, bool baseline, string? expectedInputs = null)
    {
        var policyFile = policy.PolicyFile;
        string[] args = [typeof(Adapter).Assembly.Location, "--adapter", policyFile];
        if (baseline) args = [.. args, "--baseline"];
        if (expectedInputs != null) args = [.. args, "--verify-inputs", expectedInputs];
        var plugin = new Plugin(Name, "dotnet", args, Environment.CurrentDirectory);
        Receipt? receipt = null;
        void Verify(string slot, string status, JsonElement evidence)
        {
            var value = evidence.Deserialize<Receipt>(JsonSerializerOptions.Web);
            Protocol.Require(value is { Rules: not null, Diagnostics: not null, Generators: not null, Unmatched: not null } &&
                value.Project == policy.Project && value.Rules.SequenceEqual(Compiler.Required) &&
                value.Diagnostics.All(d => d is { Line: > 0, Column: > 0, File.Length: > 0, Message.Length: > 0 } &&
                    (d.Id == "FC012" && d.Severity == "error" ||
                     d.Id == "FC012U" && d.Severity is "warning" or "error")) &&
                value.Generators.All(g => g is { Name.Length: > 0, Findings: > 0, Forbidden: >= 0,
                    First: { Id: "FC012G", Severity: "warning", Line: > 0, Column: > 0, File.Length: > 0, Message.Length: > 0 } }) &&
                value.Unmatched.All(u => u is { Reason.Length: > 0 } && policy.ReviewEntities.Any(e => e.Name == u.Name)) &&
                value.Unmatched.DistinctBy(u => u.Name).Count() == value.Unmatched.Length &&
                // Every finding is listed or counted.
                value.Diagnostics.All(d => d.Count is null or > 0) &&
                value.Diagnostics.Sum(d => (long)(d.Count ?? 1)) == value.Findings &&
                (value.BuildExit != 0) == value.Diagnostics.Any(d => d.Severity == "error") &&
                Decide(policy.Unresolved, Findings(policy, value)).Status == status, "purity-evidence");
            if (policy.AllowedProjects != null)
                Protocol.Require(value!.References is { Paths: not null } refs && refs.Count == refs.Paths.Length &&
                    refs.Paths.All(p => !string.IsNullOrWhiteSpace(p)) &&
                    refs.Paths.SequenceEqual(refs.Paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
                    "project-reference-evidence");
            receipt = value;
        }
        var result = await Transport.Run(new Job("purity", plugin, Compiler.Required, policy, Verify, baseline ? BaselineLimit : Limit), Hash(bytes));
        if (receipt == null)
        {
            if (result.Evidence is { } failure && failure.TryGetProperty("diagnostics", out var list) &&
                list.Deserialize<Diagnostic[]>(JsonSerializerOptions.Web) is { Length: > 0 } located)
                return new("check-failed", 2, policy.Project, [], located);
            var reason = result.Evidence is { } data && data.TryGetProperty("error", out var error) ?
                error.GetString() : result.Failure;
            return Report.Failure(new("AR006", "error", reason ?? "Incomplete purity check."), policy.Project);
        }
        return Evaluate(policy, receipt, result.Covered);
    }

    // Use the same projection for a verified compiler receipt from the adoption scan.
    internal static Report Evaluate(Policy policy, Receipt receipt, string[] rules)
    {
        // The adapter proves purity coverage. Only the host applies the project-reference policy.
        Diagnostic[] findings = [.. Findings(policy, receipt), .. Dependencies(policy, receipt)];
        var decision = Decide(policy.Unresolved, findings);
        string[] covered = policy.AllowedProjects == null ? rules : [.. rules, "AR004"];
        return new(decision.Status, decision.Exit, policy.Project, covered, findings,
            receipt.Generators.Length == 0 ? null : [.. receipt.Generators.Select(g =>
                new Generated(g.Name, g.Findings, g.Forbidden, policy.AcceptedGenerators.Contains(g.Name)))],
            policy.ReviewEntities.Length == 0 ? null : new Purity("pragmatic", receipt.BuildExit),
            receipt.Diagnostics.Any(d => d.Count != null) ? new Summary(receipt.Findings, receipt.Diagnostics.Length) : null);
    }
}
