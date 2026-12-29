using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Phase3;

internal sealed partial class Graph
{
    // A binding belongs to a particular call, never to a delegate signature.
    sealed record Callback(IMethodSymbol Method, IOperation? Body, Site Origin,
        Dictionary<IParameterSymbol, Callback>? Closure = null);

    Callback? Bind(IOperation op, Dictionary<IParameterSymbol, Callback> environment)
    {
        while (op is IDelegateCreationOperation d) op = d.Target;
        return op switch
        {
            IParameterReferenceOperation p => environment.GetValueOrDefault(p.Parameter),
            IMethodReferenceOperation m => new(m.Method, null, At(m.Method.ToDisplayString(), m.Syntax)),
            IAnonymousFunctionOperation f => new(f.Symbol, f.Body, At("lambda", f.Syntax), environment),
            _ => null
        };
    }

    // An incoming binding is valid only while the parameter keeps its value.
    // Resolve a single unconditional replacement at entry. Other writes and
    // writable aliases require flow analysis, so drop the original target.
    void CheckBindings(IOperation body, Dictionary<IParameterSymbol, Callback> environment)
    {
        static bool Writable(IOperation op)
        {
            while (op.Parent is ITupleOperation or IParenthesizedOperation or IConditionalOperation { IsRef:true })
                op = op.Parent;
            return op.Parent is IAssignmentOperation a && (a.Target == op || a is ISimpleAssignmentOperation { IsRef:true })
                || op.Parent is IArgumentOperation { Parameter.RefKind:RefKind.Ref or RefKind.Out }
                    or IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind:not RefKind.None } };
        }

        var first = (body as IMethodBodyOperation)?.BlockBody?.Operations.FirstOrDefault();
        var writes = body.DescendantsAndSelf().OfType<IParameterReferenceOperation>()
            .Where(p => p.Parameter.Type.TypeKind == TypeKind.Delegate && Writable(p))
            .GroupBy(p => p.Parameter, SymbolEqualityComparer.Default);
        foreach (var group in writes)
        {
            var parameter = group.First().Parameter;
            environment.Remove(parameter);
            if (group.Count() == 1 && first is IExpressionStatementOperation
                { Operation: ISimpleAssignmentOperation { IsRef:false } assignment } &&
                assignment.Target == group.First() && assignment.Value is IDelegateCreationOperation &&
                Bind(assignment.Value, environment) is { } replacement)
                environment[parameter] = replacement;
        }
    }

    static bool Captured(IOperation op, IMethodSymbol current) => op switch
    {
        ILocalReferenceOperation l => !l.Local.IsConst &&
            !SymbolEqualityComparer.Default.Equals(l.Local.ContainingSymbol, current),
        IParameterReferenceOperation p => !SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, current),
        _ => false
    };
}
