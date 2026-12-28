using ChArch;
using Architecture.Reader;
using YamlDotNet.Core;

const string help = """
    ch-arch init --template fcis [--project path/to/Core.csproj]
    ch-arch check [--format text|json|sarif]
    ch-arch --version
    Run in a trusted repository root. The fcis-core profile checks FC012 and FC012U.
    Exit codes: 0 pass, 1 block, 2 check-failed, 3 review.
    """;

if (args is ["--adapter"] && Console.IsInputRedirected) return await Adapter.Serve();
if (args is ["--version"]) { Console.WriteLine(Configuration.Version); return 0; }
if (args is ["--help"] or ["-h"]) { Console.WriteLine(help); return 0; }
var format = args is ["check", "--format", "json" or "sarif"] ? args[2] : "text";
Report report;
try
{
    if (args is ["init", "--template", "fcis"] or ["init", "--template", "fcis", "--project", _])
    {
        var project = await Configuration.Init(args.Length == 5 ? args[4] : null);
        Console.WriteLine($"Configured {project} with architecture.yaml. Run ch-arch check.");
        return 0;
    }
    if (args is not (["check"] or ["check", "--format", "text" or "json" or "sarif"]))
        throw new Problem("CLI001", help);
    report = await Adapter.Check();
}
catch (SpecError e)
{
    report = Report.Failure(new(e.Code, "error", e.Path + " · " + e.Message,
        Configuration.FileName, (int)e.At.Line, (int)e.At.Column));
}
catch (YamlException e)
{
    report = Report.Failure(new("SPEC001", "error", "Invalid YAML", Configuration.FileName,
        (int)e.Start.Line, (int)e.Start.Column));
}
catch (Problem e) { report = Report.Failure(new(e.Code, "error", e.Message)); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or
    ArgumentException or InvalidOperationException or NotSupportedException)
{
    report = Report.Failure(new("CLI003", "error", e.Message));
}
report.Print(format);
return report.Exit;
