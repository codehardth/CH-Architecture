// Regression suite. Run from src/: dotnet run --project CH.Purity.Tests -c Release [-- --update]
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using CH.Architecture;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

const string Usings = "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
    "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;";
var here = Here();
var repo = Path.GetFullPath(Path.Combine(here, "../.."));
var platform = PlatformReferences();
var rows = new List<Row>();
rows.AddRange(await Poc01());
rows.AddRange(await Poc05());
rows.AddRange(await Fixtures());

// The adversarial oracle is independent of --update and known-gaps.txt.
var adversarial = await Adversarial();
var snapshot = Path.Combine(here, "verdicts.csv");
var lines = rows.Select(r => $"{r.Suite},{r.Case},{r.Truth},{r.Verdict.ToString().ToLowerInvariant()}").Prepend("suite,case,truth,verdict").ToArray();
if (args.Contains("--update")) File.WriteAllLines(snapshot, lines);

Console.WriteLine($"{"suite",-10}{"truth",-9}{"block",6}{"review",7}{"pass",6}");
foreach (var g in rows.GroupBy(r => (r.Suite, r.Truth)))
    Console.WriteLine($"{g.Key.Suite,-10}{g.Key.Truth,-9}{g.Count(r => r.Verdict == Verdict.Block),6}" +
        $"{g.Count(r => r.Verdict == Verdict.Review),7}{g.Count(r => r.Verdict == Verdict.Pass),6}");

var failures = adversarial.Where(t => t.Expected != t.Trace.Verdict)
    .Select(t => $"Adversarial {t.Name}: expected {t.Expected}, got {t.Trace.Verdict} " +
        string.Join(" | ", t.Trace.Issues.Select(i => i.Finding.Detail))).ToList();
Console.WriteLine($"Adversarial checks: {adversarial.Count}");
failures.AddRange(await BaseCalls());
var recorded = File.ReadAllLines(snapshot);
failures.AddRange(lines.Except(recorded).Select(l => "Unexpected verdict: " + l));
failures.AddRange(recorded.Except(lines).Select(l => "Recorded verdict missing: " + l));
// Independent of the snapshot, so --update cannot hide a leak. Only pure code may pass.
var gaps = File.ReadAllLines(Path.Combine(here, "known-gaps.txt")).Where(l => l.Length > 0 && l[0] != '#').ToHashSet();
var leaks = rows.Where(r => r.Truth != "pure" && r.Verdict == Verdict.Pass).Select(r => $"{r.Suite}/{r.Case}").ToHashSet();
failures.AddRange(leaks.Except(gaps).Select(l => "LEAK, effect or unknown reported as pass: " + l));
failures.AddRange(gaps.Except(leaks).Select(l => "Gap is closed, remove it from known-gaps.txt: " + l));
foreach (var f in failures)
{
    Console.WriteLine(f);
    foreach (var r in rows.Where(r => f.Contains(r.Suite) && f.Contains(r.Case) && r.Trace.Issues.Count > 0).Take(1))
        foreach (var i in r.Trace.Issues) Console.WriteLine($"    {i.Finding.Id} {i.Finding.Detail} {i.Finding.Site}");
}
if (args.Contains("--explain"))
    foreach (var r in rows.Where(r => r.Truth == "pure" ? r.Verdict != Verdict.Pass : r.Suite == "fixtures"))
        Console.WriteLine($"{r.Suite}/{r.Case} {r.Verdict}: {string.Join(" | ", r.Trace.Issues.Select(i => i.Finding.Detail.Split(". ")[0]).Distinct())}");
Console.WriteLine(failures.Count == 0 ? $"OK, {rows.Count} cases, {gaps.Count} known gaps" : $"FAILED, {failures.Count} problems");
return failures.Count == 0 ? 0 : 1;

// 76 inputs from POC-01, including four unmarked controls. Support is visible to the scanner.
async Task<IEnumerable<Row>> Poc01()
{
    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "research/fcis/poc-01/cases.json")));
    var cases = json.RootElement.EnumerateObject().ToArray();
    var support = Compile("Support", [("Support/Lib.cs", File.ReadAllText(Path.Combine(repo, "research/fcis/poc-01/Lib.cs"))),
        ("Support/Marker.cs", "namespace Purity.Contracts; public sealed class EnforcedPureAttribute : System.Attribute {}")], [], NullableContextOptions.Disable);
    var main = Compile("Cases", cases.Select(c => ($"Cases/{c.Name}{(c.Name == "Generated" ? ".g" : "")}.cs", c.Value.GetProperty("source").GetString()!)),
        [support], NullableContextOptions.Disable);
    var graph = await Index([support, main], []);
    return cases.Select(c =>
    {
        var signature = $"Cases::M:Probe{c.Name}.Case.F";
        var entry = c.Name switch
        {
            "State" => "Cases::T:ProbeState.Case/declaration",
            "StaticInitializer" => "Cases::T:ProbeStaticInitializer.Case/static-init",
            _ => graph.Nodes.Single(n => n == signature || n.StartsWith(signature + "(", StringComparison.Ordinal) && !n.Contains('/'))
        };
        return new Row("poc01", c.Name, c.Value.GetProperty("truth").GetString()!, graph.Trace(entry));
    }).ToArray();
}

// 33 entry points across four assemblies from POC-05. Vendor stays opaque, as in its default policy.
async Task<IEnumerable<Row>> Poc05()
{
    CSharpCompilation Project(string name, params CSharpCompilation[] refs) => Compile("Shop." + name,
        Directory.GetFiles(Path.Combine(repo, "research/fcis/poc-05/Demo", name), "*.cs").Order(StringComparer.Ordinal)
            .Select(f => ($"{name}/{Path.GetFileName(f)}", File.ReadAllText(f))).Append(($"{name}/Usings.cs", Usings)), refs);
    var rules = Project("Rules");
    var pricing = Project("Pricing", rules);
    var vendor = Project("Vendor");
    var graph = await Index([rules, pricing, Project("Core", pricing, vendor, rules)], ["Shop.Vendor"]);
    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "research/fcis/poc-05/results/traces.json")));
    return json.RootElement.GetProperty("default").GetProperty("entries").EnumerateObject().Select(e =>
    {
        var truth = e.Name == "vendor-pure" ? "pure" : e.Value.GetProperty("status").GetString() switch
            { "pass" => "pure", "block" => "effect", _ => "opaque" };
        return new Row("poc05", e.Name, truth, graph.Trace(e.Value.GetProperty("entry").GetString()!));
    }).ToArray();
}

async Task<List<(string Name, Verdict Expected, Trace Trace)>> Adversarial()
{
    var file = Path.Combine(here, "Fixtures", "Adversarial.cs");
    var compilation = Compile("Adversarial.Core", [(file, File.ReadAllText(file)),
        ("src/CH.Purity.Tests/Fixtures/Usings.cs", Usings)], []);
    var graph = await Index([compilation], []);
    var tests = new List<(string, Verdict, Trace)>();
    var suite = compilation.GetTypeByMetadataName("Adversarial.Cases")!;
    foreach (var m in suite.GetMembers().OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public))
    {
        var expected = m.Name.Split('_')[0] switch
        {
            "Block" => Verdict.Block,
            "Review" => Verdict.Review,
            "Pass" => Verdict.Pass,
            _ => throw new InvalidDataException("Missing test oracle for " + m.Name)
        };
        tests.Add((m.Name, expected, graph.Trace("Adversarial.Core::" + m.GetDocumentationCommentId())));
    }
    if (tests.Count == 0) throw new InvalidDataException("Empty adversarial suite");
    return tests;
}

// A class without a constructor has no body to trace, so compare the findings of the analyzer line by line.
async Task<string[]> BaseCalls()
{
    var file = Path.Combine(here, "Fixtures", "BaseCalls.cs");
    var source = File.ReadAllLines(file);
    var compilation = Compile("BaseCalls", [(file, string.Join('\n', source)), ("src/CH.Purity.Tests/Fixtures/Usings.cs", Usings)], []);
    var found = (await compilation.WithAnalyzers([new CoreAnalyzer()]).GetAnalyzerDiagnosticsAsync()).Select(d =>
        $"{d.Location.GetLineSpan().StartLinePosition.Line + 1}: {d.Id} {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Split(": ", 2)[1].Split(". ")[0]}").Order().ToArray();
    var expected = source.Select((line, i) => (Label: line.Split(" // FC012", 2), i)).Where(x => x.Label.Length == 2)
        .Select(x => $"{x.i + 1}: FC012{x.Label[1]}").Order().ToArray();
    if (expected.Length == 0) throw new InvalidDataException("Empty base call suite");
    Console.WriteLine($"Base calls: {expected.Length}");
    return [.. expected.Except(found).Select(e => "Base call missing: " + e), .. found.Except(expected).Select(f => "Base call unexpected: " + f),
        .. found.GroupBy(f => f).Where(g => g.Count() > 1).Select(g => "Base call reported twice: " + g.Key)];
}

// Every public static method of Pure, Effects and Unknown is an entry point. Add a method to add a case.
async Task<IEnumerable<Row>> Fixtures()
{
    var files = Directory.GetFiles(Path.Combine(here, "Fixtures"), "*.cs").Where(f => Path.GetFileName(f) is not ("Adversarial.cs" or "BaseCalls.cs")).Order(StringComparer.Ordinal)
        .Select(f => ("src/CH.Purity.Tests/Fixtures/" + Path.GetFileName(f), File.ReadAllText(f))).Append(("src/CH.Purity.Tests/Fixtures/Usings.cs", Usings));
    var compilation = Compile("Dp.Core", files, []);
    var graph = await Index([compilation], []);
    return new[] { ("Pure", "pure"), ("Effects", "effect"), ("Unknown", "opaque") }.SelectMany(c =>
        compilation.GetTypeByMetadataName("Dp.Core." + c.Item1)!.GetMembers().OfType<IMethodSymbol>()
            .Where(m => m is { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public })
            .Select(m => new Row("fixtures", m.Name, c.Item2, graph.Trace("Dp.Core::" + m.GetDocumentationCommentId()))));
}

CSharpCompilation Compile(string name, IEnumerable<(string Path, string Text)> files, CSharpCompilation[] refs,
    NullableContextOptions nullable = NullableContextOptions.Enable)
{
    var compilation = CSharpCompilation.Create(name,
        files.Select(f => CSharpSyntaxTree.ParseText(f.Text, path: Path.Combine(repo, f.Path))),
        [.. platform, .. refs.Select(Emit)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: nullable));
    var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    return errors.Length == 0 ? compilation : throw new InvalidDataException(string.Join("\n", errors.Select(e => e.ToString())));
}

// Projects see each other as metadata, the way MSBuild project references work.
static MetadataReference Emit(CSharpCompilation c)
{
    var stream = new MemoryStream();
    if (!c.Emit(stream).Success) throw new InvalidDataException("Cannot emit " + c.AssemblyName);
    return MetadataReference.CreateFromImage(stream.ToArray());
}

async Task<CallGraph> Index(CSharpCompilation[] sources, string[] opaque)
{
    var index = new CallIndex([.. sources.Select(s => s.AssemblyName!)], opaque, repo);
    foreach (var c in sources)
    {
        var found = await c.WithAnalyzers([new CoreAnalyzer()]).GetAnalyzerDiagnosticsAsync();
        if (found.FirstOrDefault(d => d.Id is not ("FC012" or "FC012U")) is { } crash) throw new InvalidDataException(crash.ToString());
        index.Add(c, found);
    }
    return index.Build();
}

// Use the reference pack, not the runtime's implementation assemblies, so symbols match a real build.
static MetadataReference[] PlatformReferences()
{
    var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "../../../packs/Microsoft.NETCore.App.Ref"));
    var pack = Directory.GetDirectories(root).OrderBy(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version()).Last();
    return [.. Directory.GetFiles(Directory.GetDirectories(Path.Combine(pack, "ref")).Single(), "*.dll").Select(f => MetadataReference.CreateFromFile(f))];
}

static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

internal sealed record Row(string Suite, string Case, string Truth, Trace Trace)
{
    public Verdict Verdict => Trace.Verdict;
}
