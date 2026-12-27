using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Bounded, context-sensitive interpreter for the fixture subset. It never runs a probe.
internal sealed class Ownership(SemanticModel model, List<Diagnostic> baseline)
{
    enum Origin { Scalar, Fresh, Borrowed, Shared, Unknown }
    sealed class Cell(Origin origin, string label)
    {
        public Origin Kind = origin;
        public string Label = label;
        public Dictionary<ISymbol, Cell> Fields = new(SymbolEqualityComparer.Default);
    }

    readonly Cell scalar = new(Origin.Scalar, "value");
    readonly Cell unknown = new(Origin.Unknown, "unresolved");
    readonly HashSet<Diagnostic> modeled = [];
    readonly List<object> events = [];
    readonly List<string> verdicts = [];
    readonly List<string> stack = [];
    readonly Dictionary<ISymbol, Cell> shared = new(SymbolEqualityComparer.Default);
    Dictionary<ISymbol, Cell> locals = new(SymbolEqualityComparer.Default);
    int allocations, remaining = 128;

    static string Decision(IEnumerable<string> levels) =>
        levels.Contains("block") ? "block" : levels.Contains("review") ? "review" : "pass";
    static string Level(Diagnostic d) => d.Id == "FC012" ? "block" : "review";
    static string Detail(Diagnostic d) => d.GetMessage(CultureInfo.InvariantCulture);
    static bool IsList(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } n &&
        n.TypeArguments[0].SpecialType == SpecialType.System_Int32 &&
        n.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>" &&
        !n.Locations.Any(l => l.IsInSource);

    public object Evaluate(IMethodSymbol entry)
    {
        var input = entry.Parameters.Select(p => p.RefKind != RefKind.None || p.Type.IsReferenceType
            ? new Cell(Origin.Borrowed, "input:" + p.Name) : scalar).ToArray();
        var output = Call(entry, input, model.GetOperation(entry.DeclaringSyntaxReferences.Single().GetSyntax())!);
        if (output.Kind == Origin.Fresh)
        {
            stack.Add(entry.Name);
            Escape(output, "returned mutable object", model.GetOperation(entry.DeclaringSyntaxReferences.Single().GetSyntax())!);
            stack.Clear();
        }
        var strict = Decision(baseline.Select(Level));
        var candidate = Decision(verdicts.Concat(baseline.Where(d => !modeled.Contains(d)).Select(Level)));
        return new
        {
            strict,
            candidate,
            baseline = baseline.Select(d => new
            {
                id = d.Id,
                offset = d.Location.SourceSpan.Start,
                message = Detail(d),
                modeled = modeled.Contains(d)
            }),
            events
        };
    }

    void Event(IOperation op, string status, string reason, Cell receiver)
    {
        verdicts.Add(status);
        events.Add(new
        {
            status,
            reason,
            path = string.Join(" -> ", stack),
            origin = receiver.Label,
            offset = op.Syntax.SpanStart,
            operation = op.Syntax.ToString()
        });
    }

    // Strict results are retained verbatim. Only modeled operations at the exact
    // source span can be reclassified in the separate candidate column.
    void Model(IOperation op, string prefix)
    {
        foreach (var d in baseline)
            if (d.Location.SourceSpan == op.Syntax.Span && Detail(d).StartsWith(prefix, StringComparison.Ordinal))
                modeled.Add(d);
    }

    Cell Review(IOperation op, string reason)
    {
        Event(op, "review", reason, unknown);
        return unknown;
    }

    Cell Fresh(IOperation op) => new(Origin.Fresh, $"allocation:{++allocations}@{op.Syntax.SpanStart}");

    void Escape(Cell cell, string reason, IOperation op)
    {
        if (cell.Kind != Origin.Fresh) return;
        Event(op, "review", reason, cell);
        cell.Kind = Origin.Unknown; // mark before descending, even for cyclic field graphs
        foreach (var child in cell.Fields.Values) Escape(child, reason, op);
    }

    void Write(IOperation op, Cell receiver, string reason)
    {
        var result = receiver.Kind switch
        {
            Origin.Fresh => "pass",
            Origin.Borrowed or Origin.Shared => "block",
            _ => "review"
        };
        Event(op, result, reason, receiver);
    }

    Cell Call(IMethodSymbol method, Cell[] args, IOperation site)
    {
        if (!method.IsStatic || method.IsGenericMethod || method.IsExtern ||
            method.DeclaringSyntaxReferences.Length != 1 || args.Length != method.Parameters.Length ||
            method.DeclaringSyntaxReferences[0].SyntaxTree != model.SyntaxTree)
            return Review(site, "unsupported helper");
        if (--remaining < 0 || stack.Count >= 8 || stack.Contains(method.Name))
            return Review(site, "recursive or exhausted call budget");
        var syntax = method.DeclaringSyntaxReferences[0].GetSyntax();
        if (model.GetOperation(syntax) is not IMethodBodyOperation body)
            return Review(site, "missing method body");
        var saved = locals;
        locals = new(SymbolEqualityComparer.Default);
        for (int i = 0; i < args.Length; i++) locals[method.Parameters[i]] = args[i];
        stack.Add(method.Name);
        var result = Eval(body.BlockBody ?? body.ExpressionBody);
        stack.RemoveAt(stack.Count - 1);
        locals = saved;
        return result;
    }

    Cell Field(IFieldReferenceOperation field)
    {
        if (field.Field.IsStatic)
        {
            if (!shared.TryGetValue(field.Field, out var value))
                shared[field.Field] = value = new(Origin.Shared, "static:" + field.Field.Name);
            return value;
        }
        var owner = Eval(field.Instance);
        if (owner.Fields.TryGetValue(field.Field, out var child)) return child;
        if (owner.Kind is Origin.Shared or Origin.Borrowed)
            return owner.Fields[field.Field] = new Cell(owner.Kind, owner.Label + "." + field.Field.Name);
        return unknown;
    }

    Cell Store(IOperation op, IOperation target, IOperation? rhs)
    {
        // C# evaluates the receiver and the indices before the RHS. The RHS
        // may rebind a local that was used to find the destination.
        var receiver = target switch
        {
            IFieldReferenceOperation f => f.Field.IsStatic ? Field(f) : Eval(f.Instance),
            IPropertyReferenceOperation p => Eval(p.Instance),
            IArrayElementReferenceOperation a => Eval(a.ArrayReference),
            _ => unknown
        };
        if (target is IArrayElementReferenceOperation element)
            foreach (var index in element.Indices) Eval(index);
        var value = Eval(rhs);
        switch (target)
        {
            case ILocalReferenceOperation x when x.Local.RefKind == RefKind.None:
                locals[x.Local] = value;
                return value;
            case IParameterReferenceOperation x when x.Parameter.RefKind == RefKind.None:
                locals[x.Parameter] = value;
                return value;
            case IParameterReferenceOperation x:
                Write(op, locals[x.Parameter], "write via ref/out");
                break;
            case IArrayElementReferenceOperation array when array.Type?.SpecialType == SpecialType.System_Int32:
                Model(op, "Non-local write (strict policy): ");
                Write(op, receiver, "array write");
                break;
            case IFieldReferenceOperation f:
                var owner = receiver;
                Write(op, owner, "field write");
                if (!f.Field.IsStatic && owner.Kind == Origin.Fresh)
                {
                    Model(op, "Non-local write (strict policy): ");
                    owner.Fields[f.Field] = value;
                }
                else Escape(value, "published through field", op);
                break;
            case IPropertyReferenceOperation:
                Write(op, receiver, "property write");
                Escape(value, "handed to setter", op);
                break;
            default: return Review(op, "unmodeled destination");
        }
        return value;
    }

    Cell Invoke(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var receiver = Eval(call.Instance);
        var args = call.Arguments.Select(a => Eval(a.Value)).ToArray();
        if (IsList(method.ContainingType) && method.Name is "Add" or "Clear" or "RemoveAt")
        {
            Model(call, "Outside analyzed source: " + method.ToDisplayString() + ".");
            Write(call, receiver, "List<int>." + method.Name);
            return scalar;
        }
        if (method.IsStatic && method.DeclaringSyntaxReferences.Length == 1 &&
            call.Arguments.Select((a, i) => a.Parameter?.Ordinal == i && a.Parameter.RefKind == RefKind.None).All(x => x))
            return Call(method, args, call);
        foreach (var arg in args) Escape(arg, "passed to opaque call", call);
        Escape(receiver, "opaque receiver", call);
        return Review(call, "unmodeled call");
    }

    Cell Eval(IOperation? op)
    {
        switch (op)
        {
            case null or ILiteralOperation or IDefaultValueOperation or IEmptyOperation: return scalar;
            case IBlockOperation block:
                foreach (var item in block.Operations)
                {
                    var result = Eval(item);
                    if (item is IReturnOperation) return result;
                }
                return scalar;
            case IVariableDeclarationGroupOperation group:
                foreach (var decl in group.Declarations)
                    foreach (var v in decl.Declarators)
                    {
                        if (v.Symbol.RefKind != RefKind.None) return Review(v, "ref local");
                        locals[v.Symbol] = Eval(v.Initializer?.Value);
                    }
                return scalar;
            case IReturnOperation ret: return Eval(ret.ReturnedValue);
            case IExpressionStatementOperation expr: return Eval(expr.Operation);
            case IParameterReferenceOperation p: return locals[p.Parameter];
            case ILocalReferenceOperation x: return locals.GetValueOrDefault(x.Local, unknown);
            case IFieldReferenceOperation f: return Field(f);
            case IConversionOperation c when c.OperatorMethod is null: return Eval(c.Operand);
            case IObjectCreationOperation obj when obj.Arguments.IsEmpty && obj.Initializer == null:
                if (IsList(obj.Type))
                {
                    Model(obj, "Outside analyzed source: " + obj.Constructor!.ToDisplayString() + ".");
                    return Fresh(obj);
                }
                if (obj.Type is INamedTypeSymbol { IsSealed: true } type && obj.Constructor?.IsImplicitlyDeclared == true
                    && type.BaseType?.SpecialType == SpecialType.System_Object &&
                    type.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is ClassDeclarationSyntax boxClass &&
                    boxClass.Members.All(x => x is FieldDeclarationSyntax field &&
                        field.Declaration.Variables.All(y => y.Initializer == null)))
                    return Fresh(obj);
                return Review(obj, "unmodeled construction");
            case IArrayCreationOperation a when a.Type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Int32 }:
                foreach (var dimension in a.DimensionSizes) Eval(dimension);
                if (a.Initializer != null) foreach (var v in a.Initializer.ElementValues) Eval(v);
                return Fresh(a);
            case IPropertyReferenceOperation p when IsList(p.Instance?.Type) && p.Property.Name == "Count":
                Eval(p.Instance);
                Model(p, "Outside analyzed source: " + p.Property.ToDisplayString() + ".");
                return scalar;
            case IArrayElementReferenceOperation item when item.Type?.SpecialType == SpecialType.System_Int32:
                Eval(item.ArrayReference);
                foreach (var index in item.Indices) Eval(index);
                return scalar;
            case ISimpleAssignmentOperation set: return Store(set, set.Target, set.Value);
            case IIncrementOrDecrementOperation inc when inc.OperatorMethod == null: return Store(inc, inc.Target, null);
            case IInvocationOperation invoke: return Invoke(invoke);
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr }:
                return Review(op, "short-circuit control flow");
            case IBinaryOperation binary when binary.OperatorMethod == null:
                Eval(binary.LeftOperand);
                Eval(binary.RightOperand);
                return scalar;
            case IConditionalOperation branch when branch.Type != null:
                Eval(branch.Condition);
                if (branch.Descendants().Any(x => x is IAssignmentOperation or IIncrementOrDecrementOperation))
                    return Review(branch, "branch-dependent rebinding");
                var a1 = Eval(branch.WhenTrue);
                var a2 = Eval(branch.WhenFalse);
                if (ReferenceEquals(a1, a2)) return a1;
                if (a1.Kind == Origin.Fresh && a2.Kind == Origin.Fresh && branch.Type is IArrayTypeSymbol)
                    return Fresh(branch);
                if (a1.Kind == Origin.Borrowed && a2.Kind == Origin.Borrowed)
                    return new Cell(Origin.Borrowed, a1.Label + "|" + a2.Label);
                return Review(branch, "ambiguous branch");
            default: return Review(op, "unsupported " + op.Kind);
        }
    }
}
