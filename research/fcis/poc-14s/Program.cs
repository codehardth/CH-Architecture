using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Policy = CH.Architecture;
using PureContracts;

const int MaxDepth = 1000;
if (args.Length != 1) { Console.Error.WriteLine("Expected solution.json"); return 2; }
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, AllowDuplicateProperties = false,
    UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
};
try
{
    var input = JsonSerializer.Deserialize<Solution>(File.ReadAllText(args[0]), json) ?? throw new InvalidDataException("No solution");
    var workspace = new Workspace(Path.GetDirectoryName(Path.GetFullPath(args[0]))!, input.Projects);
    if (workspace.Sources.SelectMany(c => c.SyntaxTrees).FirstOrDefault(t => Depth(t.GetRoot()) > MaxDepth) is { } deep)
        throw new InvalidDataException($"{Path.GetRelativePath(workspace.Root, deep.FilePath)}: nested more than {MaxDepth} levels deep");
    var (declarations, problems) = Discovery.Find(workspace, input.Attributes);
    if (problems.Length > 0) throw new InvalidDataException(string.Join("; ", problems));

    var diagnostics = new List<Diagnostic>();
    var index = new Policy.CallIndex([.. workspace.Sources.Select(c => c.AssemblyName!)],
        [.. workspace.Projects.Where(p => p.Project.Opaque).Select(p => p.Compilation.AssemblyName!)], workspace.Root);
    foreach (var compilation in workspace.Sources)
    {
        var found = await new CompilationWithAnalyzers(compilation, [new Policy.CoreAnalyzer()],
            // A pragma silences a warning. It does not make the operation pure.
            new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), null, true, false, reportSuppressedDiagnostics: true)).GetAnalyzerDiagnosticsAsync();
        if (found.FirstOrDefault(d => d.Id is not ("FC012" or "FC012U")) is { } crash) throw new InvalidDataException(crash.ToString());
        diagnostics.AddRange(found);
        index.Add(compilation, found);
    }
    var graph = index.Build();
    var bodies = Bodies(workspace);
    var inert = new Inert(bodies);
    var findings = diagnostics.ToLookup(d => (d.Location.SourceTree!, d.Location.SourceSpan));
    var sited = diagnostics.ToLookup(d => (workspace.At(d.Location), d.Id, d.GetMessage(CultureInfo.InvariantCulture)));

    var contracts = declarations.Where(d => d.Standing == nameof(Standing.Contract)).DistinctBy(d => d.Member).Select(Verify).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        contracts,
        ignored = declarations.Where(d => d.Standing != nameof(Standing.Contract)).ToArray(),
        // The product policy as it stands. A marker neither adds nor removes any of these.
        diagnostics = diagnostics.Select(d => new Reported(d.Id, d.GetMessage(CultureInfo.InvariantCulture), workspace.At(d.Location), d.IsSuppressed))
            .OrderBy(d => d.Site.File, StringComparer.Ordinal).ThenBy(d => d.Site.Line).ThenBy(d => d.Site.Column).ThenBy(d => d.Id, StringComparer.Ordinal)
            .ThenBy(d => d.Detail, StringComparer.Ordinal)
    }, json));
    return 0;

    Contract Verify(Declaration declaration)
    {
        var marked = new Step("contract", declaration.Marker, declaration.Site);
        // An interface or abstract method has a contract and nothing to check it against.
        if (!graph.Nodes.Contains(declaration.Member))
            return new(declaration.Member, declaration.Marker, declaration.Site, Assessment.Decide(false, 0, 0).ToString(), [],
                [new("", "no implementation to verify", declaration.Site, [])], []);
        var walk = new Walk(workspace, bodies, findings);
        // An automatic getter has no operations, so there is nothing to walk.
        if (bodies.TryGetValue(declaration.Member, out var body)) walk.Start(body, [marked]);
        var open = walk.Gaps.Select(g => new Gap("", "not followed: " + g.Why, g.Site, [])).ToList();
        if (body == null && Doubt(declaration.Member, walk) is { } doubt) open.Add(new("", "not followed: " + doubt, declaration.Site, []));
        // Shortest path first. The walk visits operations in evaluation order, which breaks ties.
        var effects = walk.Effects.Select((e, i) => (e, i)).OrderBy(x => x.e.Path.Length).ThenBy(x => x.i).Select(x => x.e)
            .DistinctBy(e => (e.Category, e.Path[^1].Site)).ToArray();
        // f() and f().CompareTo(x) start at the same place, so match the member as well.
        var delegates = walk.DelegateCalls.ToLookup(c => (workspace.At(c.Key.Syntax),
            $"Runtime dispatch: {((Microsoft.CodeAnalysis.Operations.IInvocationOperation)c.Key).TargetMethod.ToDisplayString()}."), c => c.Value);
        var lambdas = walk.RanLambdas.Select(workspace.At).ToHashSet();

        var aside = new List<SetAside>();
        foreach (var issue in graph.Trace(declaration.Member).Issues)
        {
            var finding = issue.Finding;
            var site = new Site(finding.Site.File, finding.Site.Line, finding.Site.Column);
            var sources = sited[(site, finding.Id, finding.Detail)].ToArray();
            if (sources.Any(walk.Confirmed.Contains)) continue;
            var calls = delegates.Where(d => d.Key.Item1 == site && finding.Detail.StartsWith(d.Key.Item2, StringComparison.Ordinal)).SelectMany(d => d).ToArray();
            var reason =
                sources.Length > 0 && sources.All(d => inert.Contains(d.Location.SourceTree!, d.Location.SourceSpan)) ? "reference never runs"
                : finding.Detail == "Deferred lambda body" && bodies.Count > 0 && LambdaAt(site) is { } lambda && inert.Contains(lambda) ? "lambda never runs"
                : walk.Gaps.Count > 0 ? null
                : finding.Detail == "Deferred lambda body" && lambdas.Contains(site) ? "lambda followed at its call"
                : finding.Id == "FC012U" && calls.Length > 0 && calls.All(known => known) ? "every caller passes a known target" : null;
            if (reason != null) aside.Add(new(finding.Id, finding.Detail, site, reason));
            else open.Add(new(finding.Id, finding.Detail, site, [.. issue.Path.Select(l => new Step(l.Kind, l.To.Split("::")[1], new(l.Site.File, l.Site.Line, l.Site.Column)))]));
        }
        return new(declaration.Member, declaration.Marker, declaration.Site, Assessment.Decide(true, effects.Length, open.Count).ToString(), effects, [.. open], [.. aside]);
    }

    // An automatic getter only returns its storage. For a static property that storage is shared.
    string? Doubt(string member, Walk walk) => workspace.Sources.SelectMany(c => Discovery.Methods(c)).FirstOrDefault(m => Discovery.Key(m) == member)?.AssociatedSymbol
        is not IPropertySymbol property || !Walk.IsAutomatic(property) ? "no readable body" : Walk.StaticState(property) ? "static property"
            : walk.HasInitializers(property.ContainingType, !property.IsStatic) ? "initializers" : null;

    SyntaxNode? LambdaAt(Site site) => workspace.Sources.SelectMany(c => c.SyntaxTrees).SelectMany(t => t.GetRoot().DescendantNodes())
        .OfType<AnonymousFunctionExpressionSyntax>().FirstOrDefault(l => workspace.At(l) == site);
}
catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

// The index and the walk are recursive. A stack overflow would end the process without a report.
static int Depth(SyntaxNode root)
{
    var deepest = 0;
    var pending = new Stack<(SyntaxNode Node, int Depth)>([(root, 1)]);
    while (pending.TryPop(out var item))
    {
        deepest = Math.Max(deepest, item.Depth);
        foreach (var child in item.Node.ChildNodes()) pending.Push((child, item.Depth + 1));
    }
    return deepest;
}

static Dictionary<string, Body> Bodies(Workspace workspace)
{
    var bodies = new Dictionary<string, Body>();
    var shared = new HashSet<string>();
    foreach (var compilation in workspace.Sources)
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                var symbol = node switch
                {
                    BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax => model.GetDeclaredSymbol(node) as IMethodSymbol,
                    ArrowExpressionClauseSyntax { Parent: PropertyDeclarationSyntax or IndexerDeclarationSyntax } a => (model.GetDeclaredSymbol(a.Parent!) as IPropertySymbol)?.GetMethod,
                    _ => null
                };
                if (symbol != null && (model.GetOperation(node) ?? (node is ArrowExpressionClauseSyntax e ? model.GetOperation(e.Expression) : null)) is { } operation)
                    if (!bodies.TryAdd(Discovery.Key(symbol), new(symbol, operation, node))) shared.Add(Discovery.Key(symbol));
            }
        }
    // File-local types can share an id. Reading either body could describe the other one.
    foreach (var key in shared) bodies.Remove(key);
    return bodies;
}

record Solution(string[] Attributes, Project[] Projects);
record Reported(string Id, string Detail, Site Site, bool Suppressed);
record Gap(string Id, string Detail, Site Site, Step[] Path);
record SetAside(string Id, string Detail, Site Site, string Reason);
record Contract(string Member, string Marker, Site Declared, string Verdict, Effect[] Effects, Gap[] Open, SetAside[] SetAside);
