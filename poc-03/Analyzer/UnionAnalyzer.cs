using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CH.Architecture.Unions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Policy(string Core, string Entry, string Effect,
    string[] Namespaces, string[] Assemblies, bool Exhaustive, bool NoFallback,
    bool NoInfrastructure, bool Immutable, bool Data);

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnionAnalyzer : DiagnosticAnalyzer
{
    static DiagnosticDescriptor Rule(string id, string title) =>
        new(id, title, "{0}", "Architecture", DiagnosticSeverity.Error, true);

    static readonly DiagnosticDescriptor Config = Rule("DU000", "Invalid architecture policy or binding");
    static readonly DiagnosticDescriptor Cover = Rule("DU001", "Handle every union case explicitly");
    static readonly DiagnosticDescriptor Fallback = Rule("DU002", "Avoid union catch-all arms");
    static readonly DiagnosticDescriptor Boundary = Rule("DU003", "Keep infrastructure outside Core unions");
    static readonly DiagnosticDescriptor Mutable = Rule("DU004", "Keep union case state immutable");
    static readonly DiagnosticDescriptor Effect = Rule("DU005", "Return effects as data");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Config, Cover, Fallback, Boundary, Mutable, Effect];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze |
                                               GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start =>
        {
            Policy policy;
            try
            {
                var files = start.Options.AdditionalFiles.Where(f =>
                    Path.GetFileName(f.Path) == "architecture.json").ToList();
                if (files.Count != 1 || files[0].GetText(start.CancellationToken) is not { } text)
                    throw new JsonException("Expected one architecture.json");
                policy = JsonSerializer.Deserialize<Policy>(text.ToString(),
                    new JsonSerializerOptions { RespectRequiredConstructorParameters = true,
                                                RespectNullableAnnotations = true })
                    ?? throw new JsonException("Empty policy");
                if (policy.Entry.LastIndexOf('.') < 1 || policy.Namespaces.Length == 0 ||
                    policy.Assemblies.Length == 0 || string.IsNullOrWhiteSpace(policy.Core) ||
                    string.IsNullOrWhiteSpace(policy.Effect))
                    throw new JsonException("Incomplete binding");
            }
            catch (JsonException ex)
            {
                start.RegisterCompilationEndAction(c =>
                    c.ReportDiagnostic(Diagnostic.Create(Config, Location.None, ex.Message)));
                return;
            }
            start.RegisterSyntaxNodeAction(c => CheckSwitch(c, policy),
                SyntaxKind.SwitchExpression, SyntaxKind.SwitchStatement);
            if (start.Compilation.AssemblyName != policy.Core)
            {
                if (start.Compilation.Assembly.GetTypeByMetadataName(policy.Effect) != null)
                    start.RegisterCompilationEndAction(c =>
                        c.ReportDiagnostic(Diagnostic.Create(Config, Location.None,
                            $"{policy.Effect} is outside configured Core {policy.Core}")));
                return;
            }

            start.RegisterSyntaxNodeAction(c => CheckUnion(c, policy), SyntaxKind.UnionDeclaration);
            if (policy.Data) start.RegisterCompilationEndAction(c => CheckEntry(c, policy));
        });
    }

    static void CheckEntry(CompilationAnalysisContext c, Policy p)
    {
        var split = p.Entry.LastIndexOf('.');
        var owner = c.Compilation.Assembly.GetTypeByMetadataName(p.Entry[..split]);
        var methods = owner?.GetMembers(p.Entry[(split + 1)..]).OfType<IMethodSymbol>().ToArray() ?? [];
        var expected = c.Compilation.Assembly.GetTypeByMetadataName(p.Effect);
        if (methods.Length == 0 || expected is not { IsUnion: true })
        {
            c.ReportDiagnostic(Diagnostic.Create(Config, Location.None,
                $"Cannot bind {p.Entry} and union {p.Effect} in {p.Core}"));
            return;
        }
        foreach (var m in methods)
            if (!SymbolEqualityComparer.Default.Equals(m.ReturnType, expected) ||
                m.ReturnsByRef || m.ReturnsByRefReadonly)
                c.ReportDiagnostic(Diagnostic.Create(Effect, m.Locations.FirstOrDefault(),
                    $"{m} must return {p.Effect} by value, found {m.ReturnType}"));
    }

    // Require a whole, unguarded case pattern. A fallback never earns case coverage.
    static void CheckSwitch(SyntaxNodeAnalysisContext c, Policy p)
    {
        var input = c.Node is SwitchExpressionSyntax expr ? expr.GoverningExpression :
            ((SwitchStatementSyntax)c.Node).Expression;
        if (c.SemanticModel.GetTypeInfo(input, c.CancellationToken).Type is not { IsUnion: true } u)
            return;
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        void Catch(SyntaxNode n)
        {
            if (p.NoFallback)
                c.ReportDiagnostic(Diagnostic.Create(Fallback, n.GetLocation(),
                    $"Replace the catch-all on {u} with named cases"));
        }
        void Add(ExpressionSyntax t, bool guarded)
        {
            var type = c.SemanticModel.GetTypeInfo(t, c.CancellationToken).Type;
            if (type?.SpecialType == SpecialType.System_Object) Catch(t);
            else if (!guarded && type != null) seen.Add(type);
        }
        void Visit(PatternSyntax pattern, bool guarded)
        {
            switch (pattern)
            {
                case TypePatternSyntax t: Add(t.Type, guarded); break;
                case DeclarationPatternSyntax d: Add(d.Type, guarded); break;
                case ConstantPatternSyntax k: Add(k.Expression, guarded); break;
                case DiscardPatternSyntax or VarPatternSyntax: Catch(pattern); break;
                case ParenthesizedPatternSyntax b: Visit(b.Pattern, guarded); break;
                case BinaryPatternSyntax b when b.IsKind(SyntaxKind.OrPattern):
                    Visit(b.Left, guarded);
                    Visit(b.Right, guarded);
                    break;
                case RecursivePatternSyntax { PositionalPatternClause: null,
                        PropertyPatternClause.Subpatterns.Count: 0 } r:
                    if (r.Type is null) Catch(r);
                    else Add(r.Type, guarded);
                    break;
            }
        }
        if (c.Node is SwitchExpressionSyntax e)
            foreach (var arm in e.Arms) Visit(arm.Pattern, arm.WhenClause != null);
        else
            foreach (var label in ((SwitchStatementSyntax)c.Node).Sections.SelectMany(s => s.Labels))
                switch (label)
                {
                    case CasePatternSwitchLabelSyntax l: Visit(l.Pattern, l.WhenClause != null); break;
                    case CaseSwitchLabelSyntax l: Add(l.Value, false); break;
                    case DefaultSwitchLabelSyntax l: Catch(l); break;
                }
        var missing = u.UnionCaseTypes.Where(t => !seen.Contains(t)).Select(t => t.Name).ToArray();
        if (p.Exhaustive && missing.Length != 0)
            c.ReportDiagnostic(Diagnostic.Create(Cover, input.GetLocation(),
                $"{u} lacks unconditional coverage for {string.Join(", ", missing)}"));
    }

    static void CheckUnion(SyntaxNodeAnalysisContext c, Policy p)
    {
        var node = (UnionDeclarationSyntax)c.Node;
        if (c.SemanticModel.GetDeclaredSymbol(node, c.CancellationToken) is not INamedTypeSymbol union)
            return;
        bool effect = p.Data && union.ToDisplayString() == p.Effect;
        foreach (var root in union.UnionCaseTypes)
        {
            var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            var reported = new HashSet<string>();
            void Flag(DiagnosticDescriptor rule, string path, string reason)
            {
                if (reported.Add(rule.Id))
                    c.ReportDiagnostic(Diagnostic.Create(rule, node.Identifier.GetLocation(),
                        $"{union.Name} -> {path}: {reason}"));
            }
            void Walk(ITypeSymbol type, string path, int depth)
            {
                if (!seen.Add(type)) return;
                if (depth > 24)
                {
                    Flag(Config, path, "Payload traversal depth exceeded");
                    return;
                }
                if (type is IArrayTypeSymbol array)
                {
                    if (p.Immutable) Flag(Mutable, path, "array elements can change");
                    Walk(array.ElementType, path + "[]", depth + 1);
                    return;
                }
                string ns = type.ContainingNamespace?.ToDisplayString() ?? "";
                if (p.NoInfrastructure && (p.Namespaces.Any(n => ns == n ||
                        ns.StartsWith(n + ".", StringComparison.Ordinal)) ||
                        p.Assemblies.Contains(type.ContainingAssembly?.Name)))
                    Flag(Boundary, path, $"forbidden type {type}");
                if (type.TypeKind == TypeKind.Enum || type.SpecialType is
                    >= SpecialType.System_Boolean and <= SpecialType.System_Double
                    or SpecialType.System_String or SpecialType.System_DateTime ||
                    type.ToDisplayString() is "System.Guid" or "System.DateTimeOffset" or "System.TimeSpan")
                    return;
                if (type is not INamedTypeSymbol n)
                {
                    if (effect) Flag(Effect, path, $"unverified shape {type}");
                    return;
                }
                foreach (var arg in n.TypeArguments) Walk(arg, path + "<" + arg.Name + ">", depth + 1);
                if (n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T) return;
                if (ns == "System.Collections.Generic" &&
                    n.Name is "List" or "Dictionary" or "HashSet" or "Queue" or "Stack" or "IList" or "IDictionary")
                {
                    if (p.Immutable) Flag(Mutable, path, $"mutable collection {n}");
                    return;
                }
                bool local = SymbolEqualityComparer.Default.Equals(n.ContainingAssembly, c.Compilation.Assembly);
                if (effect && (!local || !n.IsSealed || n.TypeKind is not (TypeKind.Class or TypeKind.Struct)))
                    Flag(Effect, path, $"expected a sealed local data type, found {n}");
                if (!local || n.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return;
                if (n.BaseType is { SpecialType: SpecialType.None } parent)
                    Walk(parent, path + ".base", depth + 1);
                foreach (var member in n.GetMembers())
                {
                    if (member.IsStatic || member.IsImplicitlyDeclared) continue;
                    var next = path + "." + member.Name;
                    switch (member)
                    {
                        case IFieldSymbol f:
                            if (p.Immutable && !f.IsReadOnly) Flag(Mutable, next, "writable field");
                            Walk(f.Type, next, depth + 1);
                            break;
                        case IPropertySymbol prop:
                            if (p.Immutable && (prop.SetMethod is { IsInitOnly: false } || prop.ReturnsByRef))
                                Flag(Mutable, next, "writable property");
                            if (effect && prop.DeclaringSyntaxReferences.Any(r =>
                                r.GetSyntax() is PropertyDeclarationSyntax s &&
                                (s.ExpressionBody != null || s.AccessorList?.Accessors.Any(a =>
                                    a.Body != null || a.ExpressionBody != null) == true)))
                                Flag(Effect, next, "computed accessors are outside the data contract");
                            Walk(prop.Type, next, depth + 1);
                            break;
                        case IMethodSymbol { MethodKind: MethodKind.Ordinary } or IEventSymbol when effect:
                            Flag(Effect, next, "behavior in an effect payload");
                            break;
                    }
                }
            }
            Walk(root, root.ToDisplayString(), 0);
        }
    }
}
