using ChArch;
using Architecture.Reader;
using YamlDotNet.Core;

const string help = """
    ch-arch init --template fcis [--project path/to/Core.csproj]
    ch-arch check [--policy path/to/policy.yaml] [--format text|json|sarif]
    ch-arch --version
    Run in a trusted repository root. The default policy is architecture.yaml.
    fcis-core checks FC012 and FC012U. Set dependencies.allowProjects to also check AR004.
    Exit codes: 0 pass, 1 block, 2 check-failed, 3 review.
    """;

if (args is ["--adapter", var file] && Console.IsInputRedirected) return await Adapter.Serve(file);
if (args is ["--version"]) { Console.WriteLine(Configuration.Version); return 0; }
if (args is ["--help"] or ["-h"]) { Console.WriteLine(help); return 0; }
string? selectedPolicy = null;
string? format = null;
Report report;
try
{
    if (args is ["init", "--template", "fcis"] or ["init", "--template", "fcis", "--project", _])
    {
        var project = await Configuration.Init(args.Length == 5 ? args[4] : null);
        Console.WriteLine($"Configured {project} with architecture.yaml. Run ch-arch check.");
        return 0;
    }
    if (args is not ["check", ..]) throw new Problem("CLI001", help);
    for (var i = 1; i < args.Length; i += 2)
    {
        if (i + 1 == args.Length) throw new Problem("CLI001", help);
        var value = args[i + 1];
        if (args[i] == "--format" && format == null && value is "text" or "json" or "sarif")
            format = value;
        else if (args[i] == "--policy" && selectedPolicy == null && !value.StartsWith('-'))
            selectedPolicy = value;
        else throw new Problem("CLI001", help);
    }
    report = await Adapter.Check(selectedPolicy ?? Configuration.FileName);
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
if (selectedPolicy != null) report = report with { Policy = selectedPolicy };
report.Print(format ?? "text");
return report.Exit;
