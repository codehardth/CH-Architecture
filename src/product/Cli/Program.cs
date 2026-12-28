using ChArch;
using Architecture.Reader;
using YamlDotNet.Core;

const string help = """
    ch-arch init --template fcis [--project path/to/Core.csproj]
    ch-arch init --template solution --solution path/to/App.slnx [--policy path/to/solution.yaml]
    ch-arch schema
    ch-arch validate [--policy path/to/policy.yaml] [--format text|json|sarif]
    ch-arch check [--policy path/to/policy.yaml] [--format text|json|sarif]
    ch-arch --version
    schema writes the bundled JSON Schema to stdout.
    validate reads the policy and checks project paths without running MSBuild.
    Run in a trusted repository root. The default policy is architecture.yaml.
    fcis-core checks FC012 and FC012U. Set dependencies.allowProjects to also check AR004.
    solution checks direct Release project references (AR004) and cycles (AR002).
    Exit codes: 0 pass, 1 block, 2 check-failed, 3 review.
    """;

if (args is ["--adapter", var file] && Console.IsInputRedirected) return await Adapter.Serve(file);
if (args is ["--version"]) { Console.WriteLine(Configuration.Version); return 0; }
if (args is ["--help"] or ["-h"]) { Console.WriteLine(help); return 0; }
var validating = args is ["validate", ..];
string? selectedPolicy = null;
// Read the format first, so that a usage error is still reported in the requested form.
var format = "text";
for (var i = 1; i + 1 < args.Length && args[0] is "check" or "validate"; i++)
    if (args[i] == "--format" && args[i + 1] is "text" or "json" or "sarif") { format = args[i + 1]; break; }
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
    if (!validating && args is not ["check", ..]) throw new Problem("CLI001", help);
    var formatted = false;
    for (var i = 1; i < args.Length; i += 2)
    {
        if (i + 1 == args.Length) throw new Problem("CLI001", help);
        var value = args[i + 1];
        if (args[i] == "--format" && !formatted && value is "text" or "json" or "sarif")
            formatted = true;
        else if (args[i] == "--policy" && selectedPolicy == null && !value.StartsWith('-'))
            selectedPolicy = value;
        else throw new Problem("CLI001", help);
    }
    var fileName = selectedPolicy ?? Configuration.FileName;
    var (root, bytes) = Configuration.Document(fileName);
    if (Configuration.IsSolution(root))
    {
        var solution = await SolutionPolicy.Read(root);
        report = validating ? new Report("pass", 0, null, [], [], Solution: solution.FileName)
            : await SolutionCheck.Run(solution);
    }
    else
    {
        var policy = Configuration.Core(root, fileName);
        report = validating ? new Report("pass", 0, policy.Project, [], []) : await Adapter.Check(policy, bytes);
    }
}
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
report.Print(format);
return report.Exit;
