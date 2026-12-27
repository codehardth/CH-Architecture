using System.Globalization;
using System.Text.Json;
using CH.Architecture;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

if (args.Length != 2) throw new ArgumentException("Expected input and output paths");
var cases = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(args[0]))!;
var trees = cases.Select(c => CSharpSyntaxTree.ParseText(c.Value,
    new CSharpParseOptions(LanguageVersion.CSharp15), path: c.Key + ".cs")).ToList();
trees.Add(CSharpSyntaxTree.ParseText("""
    public sealed class IsPureAttribute : System.Attribute {}
    namespace Purity.Contracts { public sealed class EnforcedPureAttribute : System.Attribute {} }
    """, path: "Markers.cs"));
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
var compilation = CSharpCompilation.Create("ProbeCore", trees, references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, reportSuppressedDiagnostics: true));
var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
if (errors.Any()) throw new InvalidDataException(string.Join("\n", errors));
var diagnostics = await compilation.WithAnalyzers([new CoreAnalyzer()]).GetAnalyzerDiagnosticsAsync();
if (diagnostics.Any(d => d.IsSuppressed || !d.Location.IsInSource ||
    d.Id is not ("FC012" or "FC012U") || d.Location.SourceTree == trees.Last()))
    throw new InvalidDataException("Unexpected diagnostic or suppression: " + string.Join("\n", diagnostics));
var results = new SortedDictionary<string, object>(StringComparer.Ordinal);
foreach (var tree in trees.SkipLast(1))
{
    var name = Path.GetFileNameWithoutExtension(tree.FilePath);
    var model = compilation.GetSemanticModel(tree);
    var entry = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Single(x => x.Identifier.Text == "F" && x.Modifiers.Any(SyntaxKind.PublicKeyword));
    var baseline = diagnostics.Where(d => d.Location.SourceTree == tree)
        .OrderBy(d => d.Location.SourceSpan.Start).ThenBy(d => d.Id, StringComparer.Ordinal)
        .ThenBy(d => d.GetMessage(CultureInfo.InvariantCulture), StringComparer.Ordinal).ToList();
    var flow = new Ownership(model, baseline);
    results.Add(name, flow.Evaluate(model.GetDeclaredSymbol(entry)!));
}
File.WriteAllText(args[1], JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
