using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Policy = CH.Architecture;
using PureContracts;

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
    var (declarations, problems) = Discovery.Find(workspace, input.Attributes);
    if (problems.Length > 0) throw new InvalidDataException(string.Join("; ", problems));

    var diagnostics = new List<Diagnostic>();
    var index = new Policy.CallIndex([.. workspace.Sources.Select(c => c.AssemblyName!)],
        [.. workspace.Projects.Where(p => p.Project.Opaque).Select(p => p.Compilation.AssemblyName!)], workspace.Root);
    foreach (var compilation in workspace.Sources)
    {
        var found = await compilation.WithAnalyzers([new Policy.CoreAnalyzer()]).GetAnalyzerDiagnosticsAsync();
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
        diagnostics = diagnostics.Select(d => new Reported(d.Id, d.GetMessage(CultureInfo.InvariantCulture), workspace.At(d.Location)))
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
        // Shortest path first. The walk visits operations in evaluation order, which breaks ties.
        var effects = walk.Effects.Select((e, i) => (e, i)).OrderBy(x => x.e.Path.Length).ThenBy(x => x.i).Select(x => x.e)
            .DistinctBy(e => (e.Category, e.Path[^1].Site)).ToArray();
        var reached = effects.Select(e => e.Path[^1].Site).ToHashSet();
        var delegates = walk.DelegateCalls.ToLookup(c => workspace.At(c.Key.Syntax), c => c.Value);
        var lambdas = walk.RanLambdas.Select(workspace.At).ToHashSet();

        var open = new List<Gap>();
        var aside = new List<SetAside>();
        foreach (var issue in graph.Trace(declaration.Member).Issues)
        {
            var finding = issue.Finding;
            var site = new Site(finding.Site.File, finding.Site.Line, finding.Site.Column);
            if (finding.Id == "FC012" && reached.Contains(site)) continue;
            var sources = sited[(site, finding.Id, finding.Detail)].ToArray();
            var reason =
                sources.Length > 0 && sources.All(d => inert.Contains(d.Location.SourceTree!, d.Location.SourceSpan)) ? "reference never runs"
                : finding.Detail == "Deferred lambda body" && bodies.Count > 0 && LambdaAt(site) is { } lambda && inert.Contains(lambda) ? "lambda never runs"
                : !walk.Complete ? null
                : finding.Detail == "Deferred lambda body" && lambdas.Contains(site) ? "lambda followed at its call"
                : finding.Id == "FC012U" && finding.Detail.StartsWith("Runtime dispatch", StringComparison.Ordinal) &&
                    delegates[site].Any() && delegates[site].All(known => known) ? "every caller passes a known target" : null;
            if (reason != null) aside.Add(new(finding.Id, finding.Detail, site, reason));
            else open.Add(new(finding.Id, finding.Detail, site, [.. issue.Path.Select(l => new Step(l.Kind, l.To.Split("::")[1], new(l.Site.File, l.Site.Line, l.Site.Column)))]));
        }
        return new(declaration.Member, declaration.Marker, declaration.Site, Assessment.Decide(true, effects.Length, open.Count).ToString(), effects, [.. open], [.. aside]);
    }

    SyntaxNode? LambdaAt(Site site) => workspace.Sources.SelectMany(c => c.SyntaxTrees).SelectMany(t => t.GetRoot().DescendantNodes())
        .OfType<AnonymousFunctionExpressionSyntax>().FirstOrDefault(l => workspace.At(l) == site);
}
catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

static Dictionary<string, Body> Bodies(Workspace workspace)
{
    var bodies = new Dictionary<string, Body>();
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
                    bodies.TryAdd(Discovery.Key(symbol), new(symbol, operation, node));
            }
        }
    return bodies;
}

record Solution(string[] Attributes, Project[] Projects);
record Reported(string Id, string Detail, Site Site);
record Gap(string Id, string Detail, Site Site, Step[] Path);
record SetAside(string Id, string Detail, Site Site, string Reason);
record Contract(string Member, string Marker, Site Declared, string Verdict, Effect[] Effects, Gap[] Open, SetAside[] SetAside);
