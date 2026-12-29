using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace PureContracts;

/// <summary>
/// References that no call can run. This is a fact about the source location, not about one path to it, so it
/// holds for every way the policy trace reached the finding.
/// </summary>
sealed class Inert
{
    readonly HashSet<(SyntaxTree, TextSpan)> spans = [];

    public bool Contains(SyntaxTree tree, TextSpan span) => spans.Contains((tree, span));
    public bool Contains(SyntaxNode node) => Contains(node.SyntaxTree, node.Span);

    public Inert(Dictionary<string, Body> bodies)
    {
        foreach (var body in bodies.Values)
            foreach (var op in body.Operation.DescendantsAndSelf())
                switch (op)
                {
                    case INameOfOperation: AddAll(op); break;
                    // The receiver of a method group is evaluated, so only the reference itself is inert.
                    case IMethodReferenceOperation when Unused(op, bodies): Add(op); break;
                    case IAnonymousFunctionOperation when Unused(op, bodies): AddAll(op); break;
                }
    }

    void Add(IOperation op) => spans.Add((op.Syntax.SyntaxTree, op.Syntax.Span));
    void AddAll(IOperation op) { foreach (var o in op.DescendantsAndSelf()) Add(o); }

    // The value goes to a discard, to a local nobody reads, or to a parameter the target never mentions.
    static bool Unused(IOperation value, Dictionary<string, Body> bodies)
    {
        while (value.Parent is IDelegateCreationOperation or IParenthesizedOperation or IConversionOperation { OperatorMethod: null }) value = value.Parent;
        return value.Parent switch
        {
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation d } => !Mentions(value, o =>
                o is ILocalReferenceOperation l && SymbolEqualityComparer.Default.Equals(l.Local, d.Symbol)),
            ISimpleAssignmentOperation { Target: IDiscardOperation, Parent: IExpressionStatementOperation } => true,
            IArgumentOperation { Parameter: { } p, Parent: IInvocationOperation { IsVirtual: false } call } =>
                bodies.TryGetValue(Discovery.Key(call.TargetMethod), out var target) && !target.Symbol.IsOverride && !target.Symbol.IsAbstract &&
                !Mentions(target.Operation, o => o is IParameterReferenceOperation r &&
                    SymbolEqualityComparer.Default.Equals(r.Parameter, target.Symbol.Parameters[p.Ordinal])),
            _ => false
        };
    }

    static bool Mentions(IOperation from, Func<IOperation, bool> match)
    {
        while (from.Parent != null) from = from.Parent;
        return from.DescendantsAndSelf().Any(match);
    }
}
