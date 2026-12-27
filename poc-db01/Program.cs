using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

if (args.Length != 2) throw new ArgumentException("Expected input.json and output.json");
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var input = JsonSerializer.Deserialize<Input>(File.ReadAllText(args[0]), json)!;
var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
var refs = platform.Distinct().Select(file => MetadataReference.CreateFromFile(file)).ToArray();
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
var diagnostics = new SortedDictionary<string, Finding[]>(StringComparer.Ordinal);

CSharpCompilation Compile(string layer, string body, params MetadataReference[] other)
{
    var syntax = CSharpSyntaxTree.ParseText(body, new CSharpParseOptions(LanguageVersion.CSharp15), layer + ".cs");
    var compilation = CSharpCompilation.Create("Shop." + layer, [syntax], refs.Concat(other), options);
    var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0) throw new InvalidDataException(string.Join("\n", errors.AsEnumerable()));
    return compilation;
}

// Adapter metadata is deliberately visible even in negative fixtures. The
// detector tests actual symbol use, independently of compiler accessibility.
var adapter = Compile("Infrastructure", """
    namespace Shop.Infrastructure;
    [System.ComponentModel.DataAnnotations.Schema.Table("orders")]
    public record OrderRow(int Id);
    public static class Store {
        public static int Read() => System.Convert.ToInt32(new Npgsql.NpgsqlCommand("SELECT 1").ExecuteScalar());
    }
    """);
var core = Compile("Core", "namespace Shop.Core; public static class Logic { public static int Decide(int n)=> n*2; }");
var drivers = input.Policy.Providers.SelectMany(k => k.Value.Assemblies.Select(a => (a, k.Key)))
    .ToDictionary(pair => pair.a, pair => pair.Key, StringComparer.Ordinal);
var loaded = adapter.ReferencedAssemblyNames.Select(a => a.Name).ToHashSet();
foreach (var name in drivers.Keys)
    if (!loaded.Contains(name)) throw new InvalidDataException("Missing provider reference " + name);

foreach (var (id, probe) in input.Cases)
{
    var layer = input.Policy.Layers[probe.Layer];
    var compilation = probe.Layer switch
    {
        "Infrastructure" => Compile(probe.Layer, probe.Source, core.ToMetadataReference()),
        "Core" => Compile(probe.Layer, probe.Source, adapter.ToMetadataReference()),
        "Shell" => Compile(probe.Layer, probe.Source, adapter.ToMetadataReference(), core.ToMetadataReference()),
        _ => throw new InvalidDataException("Unknown project " + probe.Layer)
    };
    var tree = compilation.SyntaxTrees.Single();
    var model = compilation.GetSemanticModel(tree);
    var found = new HashSet<Finding>();
    void Add(string rule, string reason, SyntaxNode node)
    {
        var pos = node.GetLocation().GetLineSpan().StartLinePosition;
        var symbol = model.GetEnclosingSymbol(node.SpanStart);
        found.Add(new Finding(rule, reason, tree.FilePath, pos.Line + 1, pos.Character + 1,
            symbol?.Name ?? "", node.ToString()));
    }
    bool IsPersistence(INamedTypeSymbol type) => type.GetAttributes().Any(a =>
        a.AttributeClass != null && input.Policy.PersistenceAttributes.Contains(a.AttributeClass.ToDisplayString()));
    void Dependency(INamedTypeSymbol type, SyntaxNode node)
    {
        var name = type.ContainingAssembly?.Identity.Name;
        if (name == null) return;
        if (!layer.Drivers && drivers.TryGetValue(name, out var provider))
            Add("DB002", provider + " type " + type.OriginalDefinition.ToDisplayString(), node);
        if (name.StartsWith("Shop.", StringComparison.Ordinal) && name != compilation.AssemblyName &&
            !layer.DependsOn.Contains(name[5..])) Add("DB002", "Forbidden layer " + name, node);
        if (probe.Layer == "Core" && IsPersistence(type)) Add("DB003", "Mapped entity " + type.Name, node);
        if (probe.Layer == "Core" && type.OriginalDefinition.ToDisplayString() == "System.Linq.IQueryable<T>")
            Add("DB001U", "Deferred query provider", node);
    }
    foreach (var node in tree.GetRoot().DescendantNodes())
    {
        if (node is AttributeSyntax attribute && probe.Layer == "Core" &&
           model.GetSymbolInfo(attribute).Symbol is IMethodSymbol ctor &&
           input.Policy.PersistenceAttributes.Contains(ctor.ContainingType.ToDisplayString()))
            Add("DB003", "Persistence attribute " + ctor.ContainingType.Name, node);

        if (node is SimpleNameSyntax sn && model.GetSymbolInfo(sn).Symbol is INamedTypeSymbol t)
            Dependency(t, sn);

        if (node is not (InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or
                        MemberAccessExpressionSyntax or MemberBindingExpressionSyntax or ElementAccessExpressionSyntax)) continue;
        var member = model.GetSymbolInfo(node).Symbol;
        if (member is IMethodSymbol && node is not (InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax)) continue;
        if (member is not (IMethodSymbol or IPropertySymbol or IFieldSymbol)) continue;
        if (member is IMethodSymbol { ReducedFrom: { } original }) member = original;
        var owner = member.ContainingType;
        if (owner == null) continue;
        var assembly = owner.ContainingAssembly.Identity.Name;
        if (drivers.TryGetValue(assembly, out var vendor))
        {
            if (!layer.Drivers) Add("DB001", vendor + " operation " + owner.Name + (member.Name == ".ctor" ? " constructor" : "." + member.Name), node);
            continue;
        }
        if (assembly.StartsWith("Shop.", StringComparison.Ordinal)) Dependency(owner, node);
        if (probe.Layer == "Core" && input.Policy.ReviewCoreDispatch && (owner.TypeKind is TypeKind.Interface or TypeKind.Delegate ||
           member.IsAbstract || ((member.IsVirtual || member.IsOverride) && !member.IsSealed && !owner.IsSealed)))
            Add("DB001U", "Unresolved dispatch " + owner.Name + (member.Name == ".ctor" ? " constructor" : "." + member.Name), node);
    }
    diagnostics.Add(id, found.OrderBy(f => f.Rule, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Column)
        .ThenBy(f => f.Reason, StringComparer.Ordinal).ToArray());
}
File.WriteAllText(args[1], JsonSerializer.Serialize(diagnostics, json));

record Input(Policy Policy, Dictionary<string, Probe> Cases);
record Policy(Dictionary<string, Layer> Layers, Dictionary<string, Provider> Providers,
    string[] PersistenceAttributes, bool ReviewCoreDispatch);
record Layer(bool Drivers, string[] DependsOn);
record Provider(string[] Assemblies);
record Probe(string Layer, string Source);
record Finding(string Rule, string Reason, string File, int Line, int Column, string Owner, string Text);
