using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Phase3;

internal sealed partial class Graph
{
    public Decision Analyze(Entry entry)
    {
        if (entry.Scope is not ("decision" or "shell") || !methods.TryGetValue(entry.Method, out var start))
            throw new InvalidDataException("Unknown entry or scope");
        var results = new List<PathEvidence>();
        var stack = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        Visit(start.Symbol, start.Body, new(SymbolEqualityComparer.Default), [At(entry.Method, start.Body.Syntax)]);
        return Rules.Assess(entry.Method, entry.Scope, results.ToArray());

        void Visit(IMethodSymbol current, IOperation body, Dictionary<IParameterSymbol, Callback> environment, Site[] path)
        {
            if (stack.Count >= 32 || !stack.Add(current))
            {
                results.Add(new("recursive", path));
                return;
            }
            CheckBindings(body, environment);
            Walk(body);
            stack.Remove(current);

            void Record(string effect, IOperation node) => results.Add(new(effect,
                [..path, At(node.Kind.ToString(), node.Syntax)]));

            void Invoke(IMethodSymbol method, IOperation node, IEnumerable<IArgumentOperation> args, Site[] trail)
            {
                Site[] steps = [..trail, At(method.ToDisplayString(), node.Syntax)];
                if (Effect(method) is { } effect) { results.Add(new(effect, steps)); return; }
                if (method.IsVirtual || method.IsAbstract || method.IsOverride ||
                    !methods.TryGetValue(Id(method), out var next))
                {
                    results.Add(new("opaque", steps));
                    return;
                }
                results.Add(new("source-call", [..steps, At("definition", next.Body.Syntax)]));
                var bound = new Dictionary<IParameterSymbol, Callback>(SymbolEqualityComparer.Default);
                foreach (var arg in args)
                    if (arg.Parameter is { Type.TypeKind:TypeKind.Delegate } p && Bind(arg.Value, environment) is { } callback)
                        bound[next.Symbol.Parameters[p.Ordinal]] = callback;
                Visit(next.Symbol, next.Body, bound, steps);
            }

            void Walk(IOperation op)
            {
                // An uninvoked lambda is a value, not evidence that its body ran.
                if (op is IAnonymousFunctionOperation or ILocalFunctionOperation or INameOfOperation) return;
                if (op is IInvocationOperation call)
                {
                    if (call.TargetMethod.MethodKind != MethodKind.DelegateInvoke)
                        Invoke(call.TargetMethod, op, call.Arguments, path);
                    else if (call.Instance != null && Bind(call.Instance, environment) is { } callback)
                    {
                        Site[] trail = [..path, At("delegate.Invoke", call.Syntax), callback.Origin];
                        if (callback.Body == null) Invoke(callback.Method, op, call.Arguments, trail);
                        else
                        {
                            results.Add(new("callback", trail));
                            // Captures refer to the defining call, not the delegate consumer.
                            var bound = new Dictionary<IParameterSymbol, Callback>(callback.Closure!, SymbolEqualityComparer.Default);
                            foreach (var arg in call.Arguments)
                                if (arg.Parameter is { Type.TypeKind:TypeKind.Delegate } p && Bind(arg.Value, environment) is { } value)
                                    bound[callback.Method.Parameters[p.Ordinal]] = value;
                            Visit(callback.Method, callback.Body, bound, trail);
                        }
                    }
                    else Record("opaque", op);
                }
                if (op is IPropertyReferenceOperation property)
                {
                    if (Effect(property.Property) is { } kind)
                        results.Add(new(kind, [..path, At(property.Property.ToDisplayString(), op.Syntax)]));
                    else Record("opaque", op);
                }
                if (op is IObjectCreationOperation { Constructor: { } ctor } creation &&
                    !ctor.IsImplicitlyDeclared) Invoke(ctor, creation, creation.Arguments, path);
                if (op is IDynamicInvocationOperation or IInvalidOperation) Record("opaque", op);
                if (op is IFieldReferenceOperation { Field: { IsReadOnly:false, IsConst:false } } &&
                    op.Parent is not IIncrementOrDecrementOperation &&
                    !(op.Parent is IAssignmentOperation assignment && assignment.Target == op)) Record("mutable-field", op);
                var target = op switch
                {
                    IAssignmentOperation a => a.Target,
                    IIncrementOrDecrementOperation i => i.Target,
                    _ => null
                };
                if (target != null)
                {
                    if (Captured(target, current)) Record("captured-write", target);
                    else if (target is IMemberReferenceOperation or IArrayElementReferenceOperation ||
                        target is IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out })
                        Record("write", target);
                    else if (target is not ILocalReferenceOperation { Local.RefKind:RefKind.None } and not IParameterReferenceOperation)
                        Record("opaque", target);
                }
                if (Captured(op, current)) Record("mutable-capture", op);
                foreach (var child in op.ChildOperations) Walk(child);
            }
        }
    }
}
