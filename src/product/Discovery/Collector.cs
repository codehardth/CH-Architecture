using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Architecture.Discovery;

// Loaded only by Discovery.targets. Use the compiler's actual symbols, project references,
// defines and generated code. Return data through the compiler's private SARIF file.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class Collector : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Receipt = new("CHDISC001", "Discovery inventory",
        "Collected architecture evidence", "Architecture", DiagnosticSeverity.Info, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Receipt];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationAction(c =>
        {
            var input = c.Options.AdditionalFiles.Single(f => Path.GetFileName(f.Path) == "ch-arch-markers.json");
            var markers = JsonSerializer.Deserialize<Marker[]>(input.GetText(c.CancellationToken)!.ToString())!;
            var inventory = new Reader(c.Compilation, c.CancellationToken).Read(markers);
            c.ReportDiagnostic(Diagnostic.Create(Receipt, Location.None,
                ImmutableDictionary<string, string?>.Empty.Add("inventory", JsonSerializer.Serialize(inventory))));
        });
    }
}

internal sealed partial class Reader(Compilation compilation, CancellationToken cancel)
{
    private readonly Dictionary<ISymbol, List<Fact>> types = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> contracts = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> declared = new(SymbolEqualityComparer.Default);
    private static bool Same(ISymbol? left, ISymbol? right) => SymbolEqualityComparer.Default.Equals(left, right);
    private static string Name(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
    private static string Key(ITypeSymbol type) => type.ContainingAssembly.Name + "::" + Name(type);
    private static Fact At(string kind, string detail, Location location)
    {
        var span = location.GetLineSpan();
        return new(kind, detail, new(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1));
    }

    private Resolution Resolve(Marker entry)
    {
        var start = entry.Type.IndexOf('<');
        var metadata = start < 0 ? entry.Type : entry.Type[..start] + "`" + (entry.Type.Length - start - 1);
        var kind = entry.Kind == "interfaces" ? TypeKind.Interface : TypeKind.Class;
        var matches = compilation.GetTypesByMetadataName(metadata)
            .Where(t => t.TypeKind == kind && (entry.Assembly == null || entry.Assembly == t.ContainingAssembly.Name))
            .ToArray();
        if (matches.Length == 1) declared.Add(matches[0].OriginalDefinition);
        return new(entry, matches.Length switch { 0 => "missing", 1 => "resolved", _ => "ambiguous" },
            matches.Select(Key).Order(StringComparer.Ordinal).ToArray());
    }

    internal Inventory Read(Marker[] markers)
    {
        var resolutions = markers.Select(Resolve).ToArray();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var syntax in tree.GetRoot(cancel).DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(syntax, cancel) is not { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false,
                    IsGenericType: false, ContainingType: null, IsFileLocal: false } type || types.ContainsKey(type)) continue;
                var site = syntax.Identifier.GetLocation();
                var evidence = types[type] = [At("concrete", Name(type), site)];
                for (var t = type; t != null; t = t.BaseType)
                {
                    if (t.GetMembers("Id").Any(p => p is IPropertySymbol { IsStatic: false, IsIndexer: false }))
                        evidence.Add(At("identity", Key(t) + ".Id", site));
                    if (Same(type, t)) continue;
                    // Name every base, so a reviewer can see which one to configure as a marker.
                    if (t.SpecialType != SpecialType.System_Object) evidence.Add(At("inherits", Key(t), site));
                    Ancestor(t);
                }
                foreach (var contract in type.AllInterfaces) Ancestor(contract);
                void Ancestor(INamedTypeSymbol parent)
                {
                    var key = Key(parent);
                    var contract = parent.TypeKind == TypeKind.Interface;
                    if (declared.Contains(parent.OriginalDefinition)) evidence.Add(At("declared", key, site));
                    if (contract && parent is { Name: "IAggregateRoot", Arity: 0 } ||
                        !contract && parent is { Name: "AggregateRoot", Arity: 0 or 1 })
                        evidence.Add(At("convention", key, site));
                    if (contract && parent.Name == "IEntity" ||
                        !contract && parent.Name is "BaseEntity" or "Entity" or "AuditableEntity")
                        evidence.Add(At("entity-marker", key, site));
                    if (parent.Name is "IValueObject" or "ValueObject") evidence.Add(At("value-marker", key, site));
                }
                var members = type.GetMembers().Where(m => !m.IsStatic && m is IFieldSymbol or IPropertySymbol);
                foreach (var attribute in type.GetAttributes().Concat(members.SelectMany(m => m.GetAttributes())))
                {
                    if (attribute.AttributeClass is not { ContainingAssembly.Name: "System.ComponentModel.Annotations" } a) continue;
                    var kind = Name(a) switch
                    {
                        "System.ComponentModel.DataAnnotations.KeyAttribute" or
                        "System.ComponentModel.DataAnnotations.Schema.TableAttribute" => "mapping",
                        "System.ComponentModel.DataAnnotations.Schema.ComplexTypeAttribute" => "value-marker",
                        _ => null
                    };
                    if (kind != null) evidence.Add(At(kind, Name(a), attribute.ApplicationSyntaxReference!.GetSyntax(cancel).GetLocation()));
                }
                Fields(type);
            }
        }
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var syntax in tree.GetRoot(cancel).DescendantNodes())
            {
                cancel.ThrowIfCancellationRequested();
                if (syntax is InterfaceDeclarationSyntax or ClassDeclarationSyntax or RecordDeclarationSyntax &&
                    model.GetDeclaredSymbol(syntax, cancel) is INamedTypeSymbol store && contracts.Add(store))
                    Contracts(store, ((BaseTypeDeclarationSyntax)syntax).Identifier.GetLocation());
                if (fields.Count != 0 && syntax is IdentifierNameSyntax or MemberAccessExpressionSyntax or MemberBindingExpressionSyntax &&
                    model.GetOperation(syntax, cancel) is { } access)
                {
                    if (access is IFieldReferenceOperation field) Observe(field);
                    // Only code inside the owner can reach its private list through dynamic. The receiver is unknown.
                    bool Within(INamedTypeSymbol owner)
                    {
                        for (var t = model.GetEnclosingSymbol(syntax.SpanStart, cancel)?.ContainingType; t != null; t = t.ContainingType)
                            if (Same(t, owner)) return true;
                        return false;
                    }
                    if (access is IDynamicMemberReferenceOperation late)
                        foreach (var (list, uses) in fields)
                            if (list.Name == late.MemberName && Within(list.ContainingType)) uses.Add(At("unresolved-use", Name(list), syntax.GetLocation()));
                }
                if (syntax is InvocationExpressionSyntax invocation &&
                    model.GetOperation(invocation, cancel) is IInvocationOperation call &&
                    call.Arguments.Any(a => a.Parameter?.Ordinal == 0 && !a.IsImplicit && a.Value.ConstantValue is not { HasValue: true, Value: null }))
                    if (call.TargetMethod is { Name: "Save", IsStatic: false, Parameters: [var saved, ..] } &&
                        types.TryGetValue(saved.Type, out var known))
                        known.Add(At("save", Name(call.TargetMethod), invocation.GetLocation()));
                if (syntax is not (AssignmentExpressionSyntax or PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax)) continue;
                var target = model.GetOperation(syntax, cancel) switch
                {
                    IAssignmentOperation a => a.Target,
                    IIncrementOrDecrementOperation i => i.Target,
                    _ => null
                };
                if (target is IMemberReferenceOperation { Instance: IInstanceReferenceOperation
                        { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } } member &&
                    model.GetEnclosingSymbol(syntax.SpanStart, cancel) is IMethodSymbol
                        { IsStatic: false, MethodKind: MethodKind.Ordinary } within &&
                    types.TryGetValue(within.ContainingType, out var facts))
                    facts.Add(At("transition", Name(member.Member), syntax.GetLocation()));
            }
        }
        // A change such as Count++ to Count-- preserves every fact and location.
        // Bind approval to the compiler's actual inputs, including generated trees.
        var sources = compilation.SyntaxTrees.OrderBy(t => t.FilePath, StringComparer.Ordinal).Select(t => new
        {
            t.FilePath,
            Symbols = t.Options.PreprocessorSymbolNames.Order(StringComparer.Ordinal),
            Checksum = Convert.ToHexStringLower(t.GetText(cancel).GetChecksum().AsSpan())
        });
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(sources)));
        return new(compilation.Assembly.Name, resolutions, types.Select(t => new Subject(Name(t.Key), [.. t.Value]))
            .OrderBy(t => t.Type, StringComparer.Ordinal).ToArray(), Edges(), digest);
    }

    // Read the members a contract declares and inherits, such as IOrderRepository : IRepository<Order>.
    // A repository class can also name the type directly through IRepository<Order>.
    private void Contracts(INamedTypeSymbol type, Location site)
    {
        IEnumerable<INamedTypeSymbol> stores = type.TypeKind == TypeKind.Interface ? [type] :
            type.AllInterfaces.Where(i => i.IsGenericType);
        foreach (var method in stores.SelectMany(Lifecycles).Distinct<IMethodSymbol>(SymbolEqualityComparer.Default))
            if (types.TryGetValue(method.Parameters[0].Type, out var facts))
                facts.Add(At(method.Name == "Save" ? "contract" : "repository", Name(method),
                    method.Locations.FirstOrDefault(l => l.IsInSource && Same(method.ContainingType, type)) ?? site));
    }

    private static IEnumerable<IMethodSymbol> Lifecycles(INamedTypeSymbol store) =>
        store.AllInterfaces.Prepend(store).SelectMany(i => i.GetMembers()).OfType<IMethodSymbol>()
            .Where(m => Lifecycle(m, store.Name));

    // Save stands alone. Add is too common, so it needs the repository naming convention on the interface.
    // A private helper or an out parameter hands nothing over to be stored.
    private static bool Lifecycle(IMethodSymbol method, string store) => method is
        { IsStatic: false, DeclaredAccessibility: not Accessibility.Private, Parameters: [{ RefKind: not RefKind.Out }, ..] } &&
        (method.Name == "Save" || method.Name is "Add" or "AddAsync" or "SaveAsync" && store is ['I', var second, ..] &&
            !char.IsLower(second) && store.EndsWith("Repository", StringComparison.Ordinal));
}
