using System.Collections.Immutable;
using System.Text.Json;
using CH.Architecture;
using CH.Architecture.Unions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

var sdk = new CSharpParseOptions(LanguageVersion.CSharp15);
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
    nullableContextOptions: NullableContextOptions.Enable, deterministic: true);
var platform = Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll")
    .Order().Select(f => MetadataReference.CreateFromFile(f)).ToArray();
CSharpCompilation Compile(string assembly, string source, params MetadataReference[] imports) =>
    CSharpCompilation.Create(assembly, [CSharpSyntaxTree.ParseText(source, sdk, assembly + ".cs")],
        [.. platform, .. imports], options);

static MetadataReference Emit(CSharpCompilation c)
{
    using var stream = new MemoryStream();
    var result = c.Emit(stream);
    if (!result.Success)
        throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
    return MetadataReference.CreateFromImage(stream.ToArray());
}

static async Task<Diagnostic[]> Inspect(CSharpCompilation c, AnalyzerOptions files, bool core)
{
    ImmutableArray<DiagnosticAnalyzer> tools = core
        ? [new UnionAnalyzer(), new CoreAnalyzer()] : [new UnionAnalyzer()];
    var reports = await c.WithAnalyzers(tools, files).GetAnalyzerDiagnosticsAsync();
    var diagnostics = c.GetDiagnostics().Concat(reports)
        .Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
    if (diagnostics.Any(d => d.Id.StartsWith("AD") ||
            (d.Id.StartsWith("CS") && d.Severity == DiagnosticSeverity.Error)))
        throw new InvalidOperationException(string.Join("\n", diagnostics.Select(d => d.ToString())));
    return diagnostics;
}

var storage = Emit(Compile("Shop.Storage",
    "namespace Vendor { public sealed record Row(int Id); }"));
var inputs = JsonSerializer.Deserialize<Input[]>(File.ReadAllText(args[0]))!;
var output = new Dictionary<string, object>();
foreach (var input in inputs)
{
    var files = new AnalyzerOptions([new PolicyFile(input.Policy.GetRawText())]);
    var core = Compile("Shop.Core", input.Core, input.Storage ? [storage] : []);
    var shell = Compile("Shop.Shell", input.Shell, Emit(core), storage);
    // Use a real metadata boundary. Shell cannot see Core's source trees.
    var results = (await Inspect(core, files, true)).Concat(await Inspect(shell, files, false));
    output.Add(input.Id, results.Select(d =>
    {
        var line = d.Location.GetLineSpan();
        return new {
            id = d.Id, severity = d.Severity.ToString(),
            file = line.Path, line = d.Location == Location.None ? 0 : line.StartLinePosition.Line + 1,
            column = d.Location == Location.None ? 0 : line.StartLinePosition.Character + 1,
            message = d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
        };
    }).OrderBy(d => d.file).ThenBy(d => d.line).ThenBy(d => d.column)
      .ThenBy(d => d.id).ThenBy(d => d.message).ToArray());
}
File.WriteAllText(args[1], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));

internal sealed record Input(string Id, string Core, string Shell, bool Storage, JsonElement Policy);
internal sealed class PolicyFile(string content) : AdditionalText
{
    public override string Path => "architecture.json";
    public override SourceText GetText(CancellationToken token = default) => SourceText.From(content);
}
