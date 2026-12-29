using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Phase3;

internal sealed partial class Graph
{
    // A binding belongs to a particular call, never to a delegate signature.
    sealed record Callback(IMethodSymbol Method, IOperation? Body, Site Origin);

    Callback? Bind(IOperation op, Dictionary<IParameterSymbol, Callback> environment)
    {
        while (op is IDelegateCreationOperation d) op = d.Target;
        return op switch
        {
            IParameterReferenceOperation p => environment.GetValueOrDefault(p.Parameter),
            IMethodReferenceOperation m => new(m.Method, null, At(m.Method.ToDisplayString(), m.Syntax)),
            IAnonymousFunctionOperation f => new(f.Symbol, f.Body, At("lambda", f.Syntax)),
            _ => null
        };
    }

    static bool Captured(IOperation op, IMethodSymbol current) => op switch
    {
        ILocalReferenceOperation l => !l.Local.IsConst &&
            !SymbolEqualityComparer.Default.Equals(l.Local.ContainingSymbol, current),
        IParameterReferenceOperation p => !SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, current),
        _ => false
    };
}
