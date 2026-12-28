using System.Text.Json;
using CH.Architecture;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

if (args.Length != 2) throw new ArgumentException("Usage: Trace <input.json> <graph.json>");
var input = JsonSerializer.Deserialize<Scan>(File.ReadAllText(args[0]))!;
var root = Path.GetFullPath(input.Root);
var graph = new CallIndex(input.Sources, input.Opaque, root);
var projects = Directory.GetFiles(input.Capture, "*.project")
    .ToDictionary(f => Path.GetFileNameWithoutExtension(f), File.ReadAllLines);
if (!projects.Keys.ToHashSet().SetEquals(input.Sources.Concat(input.Opaque)) ||
    !projects.Values.Select(p => p[0]).ToHashSet().IsSupersetOf(projects.Values.SelectMany(p => p.Skip(1))))
    throw new InvalidDataException("Captured project set differs from declared assembly inventory");
var metadata = new Dictionary<string, PortableExecutableReference>();
foreach (var name in input.Sources.Order(StringComparer.Ordinal))
{
    var dir = Path.GetDirectoryName(projects[name][0])!;
    var lines = File.ReadAllLines(Path.Combine(input.Capture, name + ".args"));
    var command = CSharpCommandLineParser.Default.Parse(lines, dir, null, null);
    Check(command.Errors);
    var references = command.MetadataReferences.Select(r =>
    {
        if (!r.Properties.Aliases.IsDefaultOrEmpty || r.Properties.EmbedInteropTypes)
            throw new InvalidDataException("Aliased or embedded references are outside this pilot");
        var path = Path.GetFullPath(r.Reference, dir);
        if (!metadata.TryGetValue(path, out var reference))
            metadata[path] = reference = MetadataReference.CreateFromFile(path);
        return reference;
    }).ToArray();
    var sources = command.SourceFiles.Select(s => CSharpSyntaxTree.ParseText(
        File.ReadAllText(s.Path), command.ParseOptions, path: s.Path)).ToArray();
    if (sources.Length == 0 || command.CompilationName != name)
        throw new InvalidDataException($"Missing or mismatched source for {name}");
    var compilation = CSharpCompilation.Create(name, sources, references,
        command.CompilationOptions.WithReportSuppressedDiagnostics(true));
    Check(compilation.GetDiagnostics());
    var analyzer = new CoreAnalyzer();
    if (analyzer.SupportedDiagnostics.Any(d => compilation.Options.SpecificDiagnosticOptions
            .TryGetValue(d.Id, out var level) && level == ReportDiagnostic.Suppress))
        throw new InvalidDataException($"Purity diagnostic disabled in {name}");
    var diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
    if (diagnostics.Any(d => d.IsSuppressed || d.Id is not ("FC012" or "FC012U")))
        throw new InvalidDataException("Suppression or analyzer failure: " +
            string.Join("\n", diagnostics.Select(d => d.ToString())));
    graph.Add(compilation, diagnostics);
}
graph.Write(args[1]);

static void Check(IEnumerable<Diagnostic> diagnostics)
{
    var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0) throw new InvalidDataException(string.Join("\n", errors.Select(e => e.ToString())));
}

internal sealed record Scan(string Root, string Capture, string[] Sources, string[] Opaque);
