using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CH.Architecture.Layers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LayerAnalyzer : DiagnosticAnalyzer
{
    sealed record Layer(string Assembly, string Namespace, string[] Allowed, string[] Expected);
    sealed record Map(Dictionary<string, Layer> Layers, bool Immutable);

    static DiagnosticDescriptor Rule(string id, string title,
        DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        new(id, title, "{0}", "Architecture", severity, isEnabledByDefault: true);

    static readonly DiagnosticDescriptor Dependency = Rule("AR001", "Forbidden layer use");
    static readonly DiagnosticDescriptor Ownership = Rule("AR003", "Unmapped assembly or namespace");
    static readonly DiagnosticDescriptor Drift = Rule("AR005", "Implementation differs from declared uses");
    static readonly DiagnosticDescriptor Incomplete = Rule("AR006", "Policy unavailable");
    static readonly DiagnosticDescriptor Mutable = Rule("IM001", "Mutable Core state");
    static readonly DiagnosticDescriptor Receipt = Rule("CH0001", "Policy and observed uses", DiagnosticSeverity.Info);
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Dependency, Ownership, Drift, Incomplete, Mutable, Receipt];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze |
                                               GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(Start);
    }

    static void Start(CompilationStartAnalysisContext start)
    {
        string Read(string name)
        {
            var files = start.Options.AdditionalFiles.Where(f => Path.GetFileName(f.Path) == name).ToList();
            if (files.Count != 1 || files[0].GetText(start.CancellationToken) is not { } text)
                throw new JsonException($"Expected exactly one readable {name}");
            return text.ToString();
        }

        Map map;
        string hash;
        try
        {
            var layers = Read("layers.json");
            var policy = Read("architecture.json");
            map = JsonSerializer.Deserialize<Map>(layers, new JsonSerializerOptions
            {
                RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
            }) ?? throw new JsonException("Missing layer map");
            // Hash what this compiler actually read, independently of the coordinator.
            hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(layers + "\n" + policy)));
        }
        catch (JsonException ex)
        {
            start.RegisterCompilationEndAction(c =>
                c.ReportDiagnostic(Diagnostic.Create(Incomplete, Location.None, ex.Message)));
            return;
        }

        var owner = map.Layers.SingleOrDefault(pair => pair.Value.Assembly == start.Compilation.AssemblyName);
        if (owner.Value is null)
        {
            start.RegisterCompilationEndAction(c =>
                c.ReportDiagnostic(Diagnostic.Create(Ownership, Location.None, c.Compilation.AssemblyName)));
            return;
        }
        start.RegisterSymbolAction(c =>
        {
            var type = (INamedTypeSymbol)c.Symbol;
            if (type.IsImplicitlyDeclared || type.ContainingType != null) return;
            var ns = type.ContainingNamespace.ToDisplayString();
            if (ns != owner.Value.Namespace && !ns.StartsWith(owner.Value.Namespace + ".", StringComparison.Ordinal))
                c.ReportDiagnostic(Diagnostic.Create(Ownership, type.Locations.FirstOrDefault(),
                    $"{type} belongs outside {owner.Value.Namespace}"));
        }, SymbolKind.NamedType);
        if (owner.Key == "Core" && map.Immutable)
            start.RegisterSymbolAction(CheckMember, SymbolKind.Field, SymbolKind.Property);
        start.RegisterCompilationEndAction(c => Observe(c, owner.Key, map, hash));
    }

    static void CheckMember(SymbolAnalysisContext c)
    {
        var symbol = c.Symbol;
        if (symbol.IsImplicitlyDeclared || symbol.IsStatic) return;
        var (type, writable) = symbol switch
        {
            IFieldSymbol f => (f.Type, !f.IsReadOnly),
            IPropertySymbol p => (p.Type, p.SetMethod is { IsInitOnly: false } || p.ReturnsByRef),
            _ => throw new InvalidOperationException()
        };
        bool collection = type is IArrayTypeSymbol ||
            type.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
            type.Name is "List" or "Dictionary" or "HashSet" or "Stack" or "Queue" or "IList" or "IDictionary";
        if (writable || collection)
            c.ReportDiagnostic(Diagnostic.Create(Mutable, symbol.Locations.FirstOrDefault(),
                $"{symbol} exposes {(writable ? "writable state" : "a mutable collection")}"));
    }

    // Only used for diagnostic locations. The compiler, not a text scan, determines edge existence.
    static Location FirstUse(CompilationAnalysisContext c, string target)
    {
        foreach (var tree in c.Compilation.SyntaxTrees)
        {
            var model = c.Compilation.GetSemanticModel(tree);
            foreach (var n in tree.GetRoot(c.CancellationToken).DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (n.FirstAncestorOrSelf<UsingDirectiveSyntax>() != null) continue;
                var referenced = model.GetSymbolInfo(n, c.CancellationToken).Symbol;
                if (referenced?.ContainingAssembly?.Name == target) return n.GetLocation();
            }
        }
        return Location.None;
    }

    static void Observe(CompilationAnalysisContext c, string source, Map map, string hash)
    {
        var current = map.Layers[source];
        var referenced = c.Compilation.GetUsedAssemblyReferences(c.CancellationToken)
            .Select(r => c.Compilation.GetAssemblyOrModuleSymbol(r)?.Name).ToHashSet(StringComparer.Ordinal);
        var observed = map.Layers.Where(p => referenced.Contains(p.Value.Assembly))
            .Select(p => p.Key).Order(StringComparer.Ordinal).ToArray();
        foreach (var dst in observed)
        {
            if (!current.Allowed.Contains(dst))
                c.ReportDiagnostic(Diagnostic.Create(Dependency, FirstUse(c, map.Layers[dst].Assembly),
                    $"{source} -> {dst} is forbidden"));
            else if (!current.Expected.Contains(dst))
                c.ReportDiagnostic(Diagnostic.Create(Drift, FirstUse(c, map.Layers[dst].Assembly),
                    $"{source} -> {dst} is allowed but absent from expectedUses"));
        }
        foreach (var dst in current.Expected.Except(observed))
            c.ReportDiagnostic(Diagnostic.Create(Drift, Location.None,
                $"{source} -> {dst} is declared but unused"));
        c.ReportDiagnostic(Diagnostic.Create(Receipt, Location.None,
            $"{hash}|{source}|{string.Join(",", observed)}"));
    }
}
