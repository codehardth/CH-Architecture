using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

if (args.Length != 2) throw new ArgumentException("Expected input.json output.json");
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var input = JsonSerializer.Deserialize<Input>(File.ReadAllText(args[0]), json)!;
var providers = input.Policy.Providers
    .SelectMany(p => p.Value.Assemblies.Select(a => (assembly: a, provider: p.Key)))
    .ToDictionary(p => p.assembly, p => p.provider, StringComparer.Ordinal);
var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
var refs = platform.Distinct().Select(file => MetadataReference.CreateFromFile(file)).ToArray();
// Broker packages sit beside this program. Only the shared runtime directory is the standard library.
var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
    nullableContextOptions: NullableContextOptions.Enable);

CSharpCompilation Compile(string layer, string source, params MetadataReference[] extra)
{
    var tree = CSharpSyntaxTree.ParseText(source, path: layer + ".cs");
    var c = CSharpCompilation.Create("Shop." + layer, [tree], refs.Concat(extra), options);
    var errors = c.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0) throw new InvalidDataException(string.Join("\n", errors.AsEnumerable()));
    return c;
}

// Make forbidden edges resolvable so the experiment measures policy, not CS0246.
var adapter = Compile("Infrastructure", """
    namespace Shop.Infrastructure;
    public static class Outbox {
        public static void Save(string id) { }
        public static RabbitMQ.Client.IChannel Channel => throw new System.NotImplementedException();
    }
    """);
var core = Compile("Core", """
    namespace Shop.Core;
    public static class Orders { public static string Decide(string id) => id; }
    """);
var loaded = adapter.ReferencedAssemblyNames.Select(a => a.Name).ToHashSet();
foreach (var name in providers.Keys)
    if (!loaded.Contains(name)) throw new InvalidDataException("Missing assembly " + name);

Finding[] Inspect(Probe probe)
{
    var layer = input.Policy.Layers[probe.Layer];
    var compilation = probe.Layer switch
    {
        "Core" => Compile(probe.Layer, probe.Source, adapter.ToMetadataReference()),
        "Shell" => Compile(probe.Layer, probe.Source, core.ToMetadataReference(), adapter.ToMetadataReference()),
        "Infrastructure" => Compile(probe.Layer, probe.Source, core.ToMetadataReference()),
        _ => throw new InvalidDataException("Unknown layer " + probe.Layer)
    };
    var tree = compilation.SyntaxTrees.Single();
    var model = compilation.GetSemanticModel(tree);
    var found = new HashSet<Finding>();
    void Add(string rule, string reason, SyntaxNode node)
    {
        var pos = node.GetLocation().GetLineSpan().StartLinePosition;
        found.Add(new(rule, reason, tree.FilePath, pos.Line + 1, pos.Character + 1, node.ToString()));
    }

    bool Check(ISymbol symbol, SyntaxNode node, bool operation)
    {
        var assembly = symbol.ContainingAssembly?.Identity.Name;
        if (assembly is null) return false;
        if (providers.TryGetValue(assembly, out var provider))
        {
            if (!layer.Broker)
            {
                var rule = probe.Layer == "Shell" ? "MQ003" : operation ? "MQ001" : "MQ002";
                var name = symbol is ITypeSymbol ? symbol.Name : symbol.ContainingType.Name +
                    (symbol.Name == ".ctor" ? " constructor" : "." + symbol.Name);
                Add(rule, provider + (operation ? " operation " : " reference ") + name, node);
            }
            return true;
        }
        if (assembly.StartsWith("Shop.", StringComparison.Ordinal) && assembly != compilation.AssemblyName &&
            !layer.DependsOn.Contains(assembly[5..]))
            Add("MQ002", "Forbidden dependency " + assembly, node);
        return false;
    }

    bool Standard(ISymbol symbol) => symbol.ContainingAssembly is { } assembly &&
        compilation.GetMetadataReference(assembly) is PortableExecutableReference { FilePath: { } file } &&
        Path.GetDirectoryName(file) == runtime;

    // The target is chosen by the caller, so this source cannot show what runs.
    bool Opaque(ISymbol member)
    {
        if (member.ContainingType is not { } owner) return false;
        if (owner.TypeKind == TypeKind.Delegate) return true;
        if (owner.TypeKind != TypeKind.Interface && !member.IsAbstract &&
            (!(member.IsVirtual || member.IsOverride) || member.IsSealed || owner.IsSealed)) return false;
        // Reading a list or calling ToString is ordinary computation. These two exist to push values out.
        if (owner.OriginalDefinition.ToDisplayString() is "System.IObserver<T>" or "System.IProgress<T>") return true;
        var root = member;
        while (root switch
        {
            IMethodSymbol m => m.OverriddenMethod,
            IPropertySymbol p => p.OverriddenProperty,
            IEventSymbol e => e.OverriddenEvent,
            _ => (ISymbol?)null
        } is { } parent) root = parent;
        return !Standard(root);
    }

    // A library may run a callback that it receives. Inspected source shows its own calls.
    void Callbacks(IEnumerable<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments.Where(a => a.ArgumentKind == ArgumentKind.Explicit))
        {
            var value = argument.Value;
            while (value is IConversionOperation conversion) value = conversion.Operand;
            if (value is IDelegateCreationOperation creation) value = creation.Target;
            if (value is IMethodReferenceOperation method ? Opaque(method.Method)
                : value.Type?.TypeKind == TypeKind.Delegate)
                Add("MQ001U", "Unresolved callback " + value.Syntax, value.Syntax);
        }
    }

    foreach (var node in tree.GetRoot().DescendantNodes())
    {
        if (node is SimpleNameSyntax simple)
        {
            var symbol = model.GetSymbolInfo(simple).Symbol;
            if (symbol is INamedTypeSymbol type) Check(type, simple, false);
            // An attribute name binds to its constructor, not to the attribute type.
            if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } attribute &&
                simple.FirstAncestorOrSelf<AttributeSyntax>()?.Name.Span.Contains(simple.Span) == true)
                Check(attribute.ContainingType, simple, false);
            // A method group can leak a provider capability without invoking it.
            if (symbol is IMethodSymbol method && model.GetOperation(simple.Parent is MemberAccessExpressionSyntax
                    ? simple.Parent : simple) is IMethodReferenceOperation)
                Check(method.ReducedFrom ?? method, simple, false);
        }
        if (node is not (InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or
            MemberAccessExpressionSyntax or MemberBindingExpressionSyntax or ElementAccessExpressionSyntax or
            IdentifierNameSyntax)) continue;
        var op = model.GetOperation(node);
        if (op is IDynamicInvocationOperation && probe.Layer == "Core")
            Add("MQ001U", "Dynamic dispatch", node);
        ISymbol? member = op switch
        {
            IInvocationOperation call => call.TargetMethod.ReducedFrom ?? call.TargetMethod,
            IObjectCreationOperation creation => creation.Constructor,
            IPropertyReferenceOperation property => property.Property,
            IFieldReferenceOperation field => field.Field,
            IEventReferenceOperation evt => evt.Event,
            _ => null
        };
        if (member == null) continue;
        // A compile-time name is a dependency, not a call.
        bool nameOnly = node.Ancestors().OfType<InvocationExpressionSyntax>()
            .Any(i => model.GetOperation(i) is INameOfOperation);
        if (Check(member, node, !nameOnly) || nameOnly) continue;
        // Even when the caller uses var, an adapter may expose a broker object.
        if (op?.Type is INamedTypeSymbol result && providers.ContainsKey(result.ContainingAssembly.Identity.Name))
            Check(result, node, false);
        if (probe.Layer != "Core") continue;
        if (Opaque(member))
            Add("MQ001U", "Unresolved dispatch " + member.ContainingType.Name + "." + member.Name, node);
        if (!SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, compilation.Assembly))
            Callbacks(op switch
            {
                IInvocationOperation call => call.Arguments,
                IObjectCreationOperation creation => creation.Arguments,
                _ => []
            });
    }
    return found.OrderBy(f => f.Line).ThenBy(f => f.Column).ThenBy(f => f.Rule, StringComparer.Ordinal)
        .ThenBy(f => f.Reason, StringComparer.Ordinal).ToArray();
}

var results = input.Cases.ToDictionary(p => p.Key, p => Inspect(p.Value));
File.WriteAllText(args[1], JsonSerializer.Serialize(results, json));

record Input(Policy Policy, Dictionary<string, Probe> Cases);
record Policy(Dictionary<string, Layer> Layers, Dictionary<string, Provider> Providers);
record Layer(bool Broker, string[] DependsOn);
record Provider(string[] Assemblies);
record Probe(string Layer, string Source);
record Finding(string Rule, string Reason, string File, int Line, int Column, string Text);
