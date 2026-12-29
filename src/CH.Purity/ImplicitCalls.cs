using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CH.Architecture;

/// <summary>
/// Methods the compiler calls without an invocation in the source. CoreAnalyzer judges them like any
/// other member and CallIndex follows them, so both see the same set.
/// </summary>
public static class ImplicitCalls
{
    public static IEnumerable<(IMethodSymbol Method, string Kind)> Of(IOperation op) => op switch
    {
        IDeconstructionAssignmentOperation { Syntax: AssignmentExpressionSyntax s } =>
            Deconstruct(op.SemanticModel!.GetDeconstructionInfo(s)),
        IForEachLoopOperation { Syntax: ForEachVariableStatementSyntax s } =>
            Deconstruct(op.SemanticModel!.GetDeconstructionInfo(s)),
        IRecursivePatternOperation { DeconstructSymbol: IMethodSymbol m } => [(m, "deconstruct")],
        IUsingDeclarationOperation u => u.DeclarationGroup.Declarations.SelectMany(d => d.Declarators)
            .SelectMany(d => Dispose(d.Symbol.Type, u.IsAsynchronous, op)),
        IUsingOperation { Resources: IVariableDeclarationGroupOperation g } u => g.Declarations.SelectMany(d => d.Declarators)
            .SelectMany(d => Dispose(d.Symbol.Type, u.IsAsynchronous, op)),
        IUsingOperation u => Dispose(Formatting.Strip(u.Resources).Type, u.IsAsynchronous, op),
        IWithOperation { Type: INamedTypeSymbol { IsRecord: true, IsReferenceType: true } t } w =>
            !t.IsSealed && w.CloneMethod is { } clone
                ? [(clone, "virtual-clone")]
                : t.InstanceConstructors.Where(c => c.Parameters.Length == 1 &&
                    SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, t)).Select(c => (c, "copy")),
        IImplicitIndexerReferenceOperation i => Accessors(i.LengthSymbol, i.IndexerSymbol),
        IListPatternOperation { InputType: not IArrayTypeSymbol } p => Accessors(p.LengthSymbol, p.IndexerSymbol),
        ISlicePatternOperation { InputType: not IArrayTypeSymbol } p => Accessors(p.SliceSymbol),
        ICollectionExpressionOperation { ConstructMethod: { } m } => [(m, "collection")],
        _ => Formatting.Values(op).Where(v => v.ToStringCall != null)
            .Select(v => (v.ToStringCall!, v.Exact ? "sealed-format" : "format"))
    };

    /// <summary>
    /// The call to a base constructor that the compiler adds to a declared constructor. It carries the span of the whole
    /// declaration and no operation action receives it, so its findings sit on the constructor name instead.
    /// </summary>
    public static bool IsBase(IOperation op) => op is IInvocationOperation { IsImplicit: true,
        TargetMethod.MethodKind: MethodKind.Constructor, Syntax: ConstructorDeclarationSyntax };

    /// <summary>Where a finding about this operation is reported.</summary>
    public static Location At(IOperation op) =>
        IsBase(op) ? ((ConstructorDeclarationSyntax)op.Syntax).Identifier.GetLocation() : op.Syntax.GetLocation();

    /// <summary>
    /// The base constructor behind a constructor without a body. The compiler offers no operation for it, so this follows
    /// the overload rules. Null means that several could match.
    /// </summary>
    public static IMethodSymbol? SynthesizedBase(IMethodSymbol ctor, Compilation compilation)
    {
        var type = ctor.ContainingType;
        var parent = type.BaseType!;
        var candidates = parent.InstanceConstructors.Where(c => IsCopy(ctor)
            ? c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, parent)
            : c.Parameters.All(p => p.IsOptional || p.IsParams) && compilation.IsSymbolAccessibleWithin(c, type)).ToArray();
        if (candidates.Length == 1) return candidates[0];
        // An overload without parameters wins over default values, unless a priority says otherwise.
        return candidates.Any(c => c.GetAttributes().Any(a => a.AttributeClass?.Name == "OverloadResolutionPriorityAttribute")) ? null
            : candidates.FirstOrDefault(c => c.Parameters.IsEmpty);
    }

    /// <summary>params Items items creates an Items even when the call passes nothing. An array or a span runs no code.</summary>
    public static bool BuildsCollection(IMethodSymbol ctor) => ctor.Parameters is [.., { IsParams: true, Type: not IArrayTypeSymbol } last] &&
        !(last.Type.Name is "Span" or "ReadOnlySpan" && last.Type.ContainingNamespace.ToDisplayString() == "System");

    public static bool IsCopy(IMethodSymbol ctor) => ctor is { IsImplicitlyDeclared: true, ContainingType.IsRecord: true, Parameters: [var other] } &&
        SymbolEqualityComparer.Default.Equals(other.Type, ctor.ContainingType);

    static IEnumerable<(IMethodSymbol, string)> Deconstruct(DeconstructionInfo info)
    {
        if (info.Conversion?.MethodSymbol is { } conversion) yield return (conversion, "element-conversion");
        if (info.Method != null) yield return (info.Method, "deconstruct");
        foreach (var call in info.Nested.SelectMany(Deconstruct)) yield return call;
    }

    static IEnumerable<(IMethodSymbol, string)> Dispose(ITypeSymbol? type, bool isAsync, IOperation op)
    {
        if (type is null) yield break; // using (null)
        var contract = op.SemanticModel!.Compilation.GetTypeByMetadataName(isAsync ? "System.IAsyncDisposable" : "System.IDisposable")
            ?.GetMembers(isAsync ? "DisposeAsync" : "Dispose").OfType<IMethodSymbol>().Single();
        if (contract is null) yield break;
        // A derived type can reimplement the interface even when Dispose itself is nonvirtual.
        if (!type.IsSealed && !type.IsValueType) yield return (contract, "dispose-dispatch");
        // Ref structs and async resources can match by name alone. The interface method is the fallback, which needs review.
        yield return (type.FindImplementationForInterfaceMember(contract) as IMethodSymbol
            ?? type.GetMembers(contract.Name).OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.All(p => p.IsOptional))
            ?? contract, "dispose");
    }

    static IEnumerable<(IMethodSymbol, string)> Accessors(params ISymbol?[] members) =>
        members.Select(m => m is IPropertySymbol p ? p.GetMethod : m as IMethodSymbol).OfType<IMethodSymbol>().Select(m => (m, "index"));
}
