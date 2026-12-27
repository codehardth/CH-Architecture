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
        _ => []
    };

    static IEnumerable<(IMethodSymbol, string)> Deconstruct(DeconstructionInfo info)
    {
        if (info.Conversion?.MethodSymbol is { } conversion) yield return (conversion, "element-conversion");
        if (info.Method != null) yield return (info.Method, "deconstruct");
        foreach (var call in info.Nested.SelectMany(Deconstruct)) yield return call;
    }
}
