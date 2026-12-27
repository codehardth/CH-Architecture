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
        // The synthesized clone calls the copy constructor, which a record may declare itself.
        IWithOperation { Type: INamedTypeSymbol { IsRecord: true, IsReferenceType: true } t } => t.InstanceConstructors
            .Where(c => !c.IsImplicitlyDeclared && c.Parameters.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, t)).Select(c => (c, "copy")),
        IImplicitIndexerReferenceOperation i => Accessors(i.LengthSymbol, i.IndexerSymbol),
        IListPatternOperation { InputType: not IArrayTypeSymbol } p => Accessors(p.LengthSymbol, p.IndexerSymbol),
        ISlicePatternOperation { InputType: not IArrayTypeSymbol } p => Accessors(p.SliceSymbol),
        ICollectionExpressionOperation { ConstructMethod: { } m } => [(m, "collection")],
        _ => Formatting.Values(op).Select(v => v.ToStringCall).OfType<IMethodSymbol>().Select(m => (m, "format"))
    };

    static IEnumerable<(IMethodSymbol, string)> Deconstruct(DeconstructionInfo info)
    {
        if (info.Method != null) yield return (info.Method, "deconstruct");
        foreach (var call in info.Nested.SelectMany(Deconstruct)) yield return call;
    }

    static IEnumerable<(IMethodSymbol, string)> Dispose(ITypeSymbol? type, bool isAsync, IOperation op)
    {
        if (type is null) yield break; // using (null)
        var contract = op.SemanticModel!.Compilation.GetTypeByMetadataName(isAsync ? "System.IAsyncDisposable" : "System.IDisposable")
            ?.GetMembers(isAsync ? "DisposeAsync" : "Dispose").OfType<IMethodSymbol>().Single();
        if (contract is null) yield break;
        // Ref structs and async resources can match by name alone. The interface method is the fallback, which needs review.
        yield return (type.FindImplementationForInterfaceMember(contract) as IMethodSymbol
            ?? type.GetMembers(contract.Name).OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.All(p => p.IsOptional))
            ?? contract, "dispose");
    }

    static IEnumerable<(IMethodSymbol, string)> Accessors(params ISymbol?[] members) =>
        members.Select(m => m is IPropertySymbol p ? p.GetMethod : m as IMethodSymbol).OfType<IMethodSymbol>().Select(m => (m, "index"));
}
