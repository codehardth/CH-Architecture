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
    /// True when a constructor calls its base class and the source does not say so. The compiler gives this call no
    /// operation, not even in the body of an explicit constructor. Target is null if several overloads could match.
    /// </summary>
    public static bool ImplicitBase(IMethodSymbol ctor, out IMethodSymbol? target)
    {
        target = null;
        var type = ctor.ContainingType;
        if (ctor is not { MethodKind: MethodKind.Constructor, IsExtern: false } || type is not { TypeKind: TypeKind.Class,
            BaseType: { SpecialType: not SpecialType.System_Object, TypeKind: not TypeKind.Error } parent }) return false;
        // A synthesized copy constructor calls the copy constructor of its base.
        var copy = type.IsRecord && ctor.IsImplicitlyDeclared && ctor.Parameters.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(ctor.Parameters[0].Type, type);
        foreach (var part in new[] { ctor, ctor.PartialImplementationPart, ctor.PartialDefinitionPart }.OfType<IMethodSymbol>())
            foreach (var syntax in part.IsImplicitlyDeclared ? [] : part.DeclaringSyntaxReferences.Select(r => r.GetSyntax()))
                if (syntax is ConstructorDeclarationSyntax { Initializer: not null } or
                    TypeDeclarationSyntax { BaseList.Types: [PrimaryConstructorBaseTypeSyntax, ..] }) return false;
        var candidates = parent.InstanceConstructors.Where(c => copy
            ? c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, parent)
            : c.Parameters.All(p => p.IsOptional || p.IsParams)).ToArray();
        // An overload without parameters wins over one that needs default values.
        target = candidates.FirstOrDefault(c => c.Parameters.IsEmpty) ?? (candidates.Length == 1 ? candidates[0] : null);
        return true;
    }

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
