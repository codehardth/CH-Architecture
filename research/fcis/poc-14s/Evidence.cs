using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PureContracts;

/// <summary>Code that runs and that this walk did not check. One gap is enough to withhold Verified.</summary>
record Unchecked(string Why, Site Site);
record Step(string Kind, string Member, Site Site);
/// <summary>An operation that runs when the marked method runs. The path starts at the marked method.</summary>
record Effect(string Category, string Operation, string Policy, Step[] Path);
record Body(IMethodSymbol Symbol, IOperation Operation, SyntaxNode Declaration);

/// <summary>
/// Follows what a call to one marked method executes. The product analyzer decides which operations are
/// forbidden. This walk decides whether one of them is reached, and which delegate a call site receives.
/// Anything it cannot follow becomes a gap, and nothing is set aside on partial evidence.
/// </summary>
sealed class Walk(Workspace workspace, Dictionary<string, Body> bodies, ILookup<(SyntaxTree, Microsoft.CodeAnalysis.Text.TextSpan), Diagnostic> findings)
{
    const int MaxDepth = 32, MaxOperations = 20_000;

    /// <summary>A delegate value together with the place that created it.</summary>
    sealed record Target(IMethodSymbol Method, IAnonymousFunctionOperation? Lambda, Step Origin, Frame Closure);

    /// <summary>What one activation of a body knows about its caller's values.</summary>
    sealed class Frame
    {
        /// <summary>Parameters whose objects the caller of the marked method can also see.</summary>
        public HashSet<IParameterSymbol> External { get; } = new(SymbolEqualityComparer.Default);
        /// <summary>By-reference parameters whose storage belongs to that caller.</summary>
        public HashSet<IParameterSymbol> ExternalStorage { get; } = new(SymbolEqualityComparer.Default);
        public Dictionary<IParameterSymbol, Target> Delegates { get; } = new(SymbolEqualityComparer.Default);
        /// <summary>Objects reachable from this are visible outside.</summary>
        public bool ThisExternal { get; init; }
        /// <summary>The fields of this are themselves outside. False for a struct that was copied.</summary>
        public bool ThisStorage { get; init; }
        public required IOperation Root { get; init; }
    }

    readonly HashSet<string> active = [];
    readonly Dictionary<SyntaxNode, bool> live = [];
    int operations;

    public List<Effect> Effects { get; } = [];
    public List<Unchecked> Gaps { get; } = [];
    /// <summary>Delegate call sites, and whether every visit knew the target.</summary>
    public Dictionary<IOperation, bool> DelegateCalls { get; } = [];
    /// <summary>Lambdas that ran with a body simple enough to need nothing beyond the analyzer's own findings.</summary>
    public HashSet<SyntaxNode> RanLambdas { get; } = [];

    void Skip(string why, SyntaxNode node)
    {
        var gap = new Unchecked(why, workspace.At(node));
        if (!Gaps.Contains(gap)) Gaps.Add(gap);
    }

    public void Start(Body body, Step[] path)
    {
        var outside = body.Symbol.MethodKind != MethodKind.Constructor;
        var frame = new Frame { ThisExternal = outside, ThisStorage = outside, Root = body.Operation };
        if (HasInitializers(body.Symbol.ContainingType, !outside)) Skip("initializers", body.Declaration);
        for (var m = body.Symbol; m != null; m = m.ContainingSymbol as IMethodSymbol) // a local function sees its parents' parameters
            foreach (var p in m.Parameters) { frame.External.Add(p); frame.ExternalStorage.Add(p); }
        Enter(body, frame, path);
    }

    void Enter(Body body, Frame frame, Step[] path)
    {
        var key = Discovery.Key(body.Symbol);
        // Calling an iterator only creates it. Its body runs when somebody enumerates the result.
        if (body.Operation.Descendants().Any(o => o.Kind is OperationKind.YieldReturn or OperationKind.YieldBreak)) { Skip("iterator body", body.Declaration); return; }
        if (active.Contains(key))
        {
            // The body is already being visited. Only a different delegate could make this visit matter.
            if (frame.Delegates.Count > 0 || body.Symbol.Parameters.Any(p => p.Type.TypeKind == TypeKind.Delegate)) Skip("recursion with a delegate", body.Declaration);
            return;
        }
        if (active.Count >= MaxDepth) { Skip("call depth", body.Declaration); return; }
        active.Add(key);
        Visit(body.Operation, frame, path);
        active.Remove(key);
    }

    void Visit(IOperation op, Frame frame, Step[] path)
    {
        if (++operations > MaxOperations) { Skip("operation limit", frame.Root.Syntax); return; }
        // Creating a function value does not run it, and nameof is a constant.
        if (op is INameOfOperation or IAnonymousFunctionOperation || op is ILocalFunctionOperation && op != frame.Root) return;
        if (op.Syntax is StatementSyntax statement && op.Parent != null && !Live(statement, op)) return;
        if (op is IConditionalOperation { Condition.ConstantValue: { HasValue: true, Value: bool known } } choice)
        {
            if ((known ? choice.WhenTrue : choice.WhenFalse) is { } taken) Visit(taken, frame, path);
            return;
        }
        if (op is IInvocationOperation skipped && Omitted(skipped)) return;
        // A constant decides these before the other operand runs.
        if (op is IBinaryOperation { OperatorMethod: null, OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr,
                LeftOperand.ConstantValue: { HasValue: true, Value: bool left } } logic && left == (logic.OperatorKind == BinaryOperatorKind.ConditionalOr)) return;
        if (op is ICoalesceOperation { Value.ConstantValue: { HasValue: true, Value: not null } }) return;
        if (op is ISwitchExpressionOperation { Value.ConstantValue.HasValue: true } or ISwitchOperation { Value.ConstantValue.HasValue: true })
        { Skip("switch on a constant", op.Syntax); return; }
        if (Hidden(op) is { } hidden) Skip(hidden, op.Syntax);

        // Children first, in evaluation order. A receiver or argument runs before the call.
        foreach (var child in op.ChildOperations) Visit(child, frame, path);
        Record(op, frame, path);
        switch (op)
        {
            case IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke } call: InvokeDelegate(call, frame, path); break;
            case IInvocationOperation call:
                foreach (var argument in call.Arguments) RunInline(call, argument, frame, path);
                Follow(call.TargetMethod, call, call.Instance, call.Arguments, "call", call.IsVirtual, frame, path);
                break;
            case IObjectCreationOperation { Constructor: { } ctor } creation:
                Follow(ctor, creation, null, creation.Arguments, "new", false, frame, path);
                break;
            case IPropertyReferenceOperation property:
                var written = property.Parent is IAssignmentOperation a && a.Target == property;
                var both = property.Parent is ICompoundAssignmentOperation or ICoalesceAssignmentOperation or IIncrementOrDecrementOperation;
                var dispatched = property.Property is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true };
                if ((!written || both) && property.Property.GetMethod is { } get)
                    Follow(get, property, property.Instance, property.Arguments, "get", dispatched, frame, path);
                if ((written || both) && property.Property.SetMethod is { } set)
                    Follow(set, property, property.Instance, property.Arguments, "set", dispatched, frame, path);
                break;
            // A library that receives a method group may call it with anything.
            case IMethodReferenceOperation group when InSource(group.Method) && Receiver(group) is { } host && !InSource(host):
                Skip("method group passed to a library", op.Syntax);
                break;
            case IBinaryOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case IUnaryOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case IConversionOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case IIncrementOrDecrementOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case ICompoundAssignmentOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
        }
        // Disposal, deconstruction, formatting and similar compiler calls into source are left to the policy trace.
        if (CH.Architecture.ImplicitCalls.Of(op).Any(c => InSource(c.Method))) Skip("compiler-generated call", op.Syntax);
    }

    // The policy trace does not see these. Without a gap, silence would read as proof. An operation that is not
    // listed is a gap too, so a new language feature cannot pass unnoticed.
    string? Hidden(IOperation op) => op switch
    {
        IPropertyReferenceOperation { Property: { IsStatic: true } p } when StaticState(p) => "static property",
        ICompoundAssignmentOperation a when a.InConversion.IsUserDefined || a.OutConversion.IsUserDefined => "user-defined conversion",
        ICoalesceOperation c when c.ValueConversion.IsUserDefined => "user-defined conversion",
        IForEachLoopOperation { Syntax: CommonForEachStatementSyntax f } when op.SemanticModel!.GetForEachStatementInfo(f) is var info &&
            (info.ElementConversion.IsUserDefined || info.CurrentConversion.IsUserDefined ||
             info.GetEnumeratorMethod is { } get && InSource(get) || info.MoveNextMethod is { } next && InSource(next)) => "enumeration in source",
        ICollectionExpressionOperation { Type: INamedTypeSymbol t } when t.Locations.Any(l => l.IsInSource) => "collection expression over a source type",
        ILoopOperation or ICaseClauseOperation => null,
        _ => op.Kind is OperationKind.Block or OperationKind.VariableDeclarationGroup or OperationKind.VariableDeclaration or OperationKind.VariableDeclarator
            or OperationKind.VariableInitializer or OperationKind.ExpressionStatement or OperationKind.Return or OperationKind.Literal or OperationKind.Conversion
            or OperationKind.Invocation or OperationKind.PropertyReference or OperationKind.FieldReference or OperationKind.ParameterReference
            or OperationKind.LocalReference or OperationKind.InstanceReference or OperationKind.ObjectCreation or OperationKind.ObjectOrCollectionInitializer
            or OperationKind.MemberInitializer or OperationKind.Argument or OperationKind.Binary or OperationKind.Unary or OperationKind.SimpleAssignment
            or OperationKind.CompoundAssignment or OperationKind.CoalesceAssignment or OperationKind.Increment or OperationKind.Decrement
            or OperationKind.Conditional or OperationKind.Coalesce or OperationKind.ConditionalAccess or OperationKind.ConditionalAccessInstance
            or OperationKind.Switch or OperationKind.SwitchCase or OperationKind.SwitchExpression or OperationKind.SwitchExpressionArm
            or OperationKind.ConstantPattern or OperationKind.DeclarationPattern or OperationKind.RelationalPattern or OperationKind.NegatedPattern
            or OperationKind.BinaryPattern or OperationKind.TypePattern or OperationKind.DiscardPattern or OperationKind.RecursivePattern
            or OperationKind.PropertySubpattern or OperationKind.ListPattern or OperationKind.SlicePattern or OperationKind.IsType or OperationKind.IsPattern
            or OperationKind.Labeled or OperationKind.Branch or OperationKind.Empty or OperationKind.Throw or OperationKind.Try or OperationKind.CatchClause
            or OperationKind.Tuple or OperationKind.Discard or OperationKind.DeclarationExpression or OperationKind.DeconstructionAssignment
            or OperationKind.ArrayCreation or OperationKind.ArrayInitializer or OperationKind.ArrayElementReference or OperationKind.DefaultValue
            or OperationKind.SizeOf or OperationKind.TypeOf or OperationKind.InterpolatedString or OperationKind.InterpolatedStringText
            or OperationKind.Interpolation or OperationKind.Parenthesized or OperationKind.DelegateCreation or OperationKind.MethodReference
            or OperationKind.AnonymousObjectCreation or OperationKind.MethodBody or OperationKind.ConstructorBody or OperationKind.LocalFunction
            or OperationKind.Range or OperationKind.Utf8String or OperationKind.CollectionExpression or OperationKind.Spread
            or OperationKind.With or OperationKind.Using or OperationKind.UsingDeclaration or OperationKind.ImplicitIndexerReference
            // The analyzer always reports these itself.
            or OperationKind.EventAssignment or OperationKind.Lock or OperationKind.Await or OperationKind.AddressOf ? null : "unsupported operation " + op.Kind
    };

    /// <summary>A static automatic property, unless it is read-only and holds a plain value.</summary>
    public static bool StaticState(IPropertySymbol p) => p.IsStatic && p.Locations.Any(l => l.IsInSource) && IsAutomatic(p) &&
        !(p.SetMethod == null && (p.Type.TypeKind == TypeKind.Enum || p.Type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_String));

    static IMethodSymbol? Receiver(IOperation value)
    {
        while (value.Parent is IDelegateCreationOperation or IParenthesizedOperation or IConversionOperation) value = value.Parent;
        return value.Parent is not IArgumentOperation argument ? null : argument.Parent switch
        {
            IInvocationOperation i => i.TargetMethod,
            IObjectCreationOperation n => n.Constructor,
            _ => null
        };
    }

    // ---- Calls ----

    bool InSource(IMethodSymbol method) => workspace.Sources.Any(c => c.AssemblyName == method.ContainingAssembly?.Identity.Name);

    void Follow(IMethodSymbol method, IOperation site, IOperation? instance, IEnumerable<IArgumentOperation> arguments, string kind, bool dispatched,
        Frame frame, Step[] path)
    {
        if (!InSource(method)) return; // The analyzer reports every library member it does not know.
        method = (method.ReducedFrom ?? method).OriginalDefinition;
        if (dispatched || !bodies.TryGetValue(Discovery.Key(method), out var body))
        {
            // An automatic property has no code. Any other missing body may hide a delegate call.
            if (dispatched || !Trivial(method)) Skip(dispatched ? "overridable call" : "call without a readable body", site.Syntax);
            return;
        }
        // Initializers and static constructors run too, and only the policy trace follows them.
        if (HasInitializers(body.Symbol.ContainingType, method.MethodKind == MethodKind.Constructor)) Skip("initializers", site.Syntax);
        var next = new Frame
        {
            ThisExternal = instance != null && Shared(instance, frame),
            ThisStorage = instance != null && (instance.Type is { IsValueType: true } ? Place(instance, frame) : Shared(instance, frame)),
            Root = body.Operation
        };
        if (body.Symbol.MethodKind == MethodKind.LocalFunction)
        {
            next = new Frame { ThisExternal = frame.ThisExternal, ThisStorage = frame.ThisStorage, Root = body.Operation };
            next.External.UnionWith(frame.External);
            next.ExternalStorage.UnionWith(frame.ExternalStorage);
            foreach (var pair in frame.Delegates) next.Delegates[pair.Key] = pair.Value;
        }
        foreach (var argument in arguments)
            if (argument.Parameter is { } declared) Bind(argument, body.Symbol.Parameters[declared.Ordinal], frame, next, path);
        Enter(body, next, [.. path, new(kind, Display(method), workspace.At(site.Syntax))]);
    }

    void Bind(IArgumentOperation argument, IParameterSymbol parameter, Frame frame, Frame next, Step[] path)
    {
        next.External.Remove(parameter);
        next.ExternalStorage.Remove(parameter);
        next.Delegates.Remove(parameter);
        if (Shared(argument.Value, frame)) next.External.Add(parameter);
        if (parameter.RefKind != RefKind.None && ExternalStorage(argument.Value, frame)) next.ExternalStorage.Add(parameter);
        if (parameter.Type.TypeKind == TypeKind.Delegate && parameter.RefKind == RefKind.None && !Rebound(parameter, next.Root) &&
            Resolve(argument.Value, frame) is { } target) next.Delegates[parameter] = target;
    }

    void InvokeDelegate(IInvocationOperation call, Frame frame, Step[] path)
    {
        var target = call.Instance == null ? null : Resolve(call.Instance, frame);
        DelegateCalls[call] = DelegateCalls.GetValueOrDefault(call, true) && target != null;
        if (target == null) return;
        Step[] steps = [.. path, new("delegate", "Invoke", workspace.At(call.Syntax)), target.Origin];
        if (target.Lambda is { } lambda) { RunLambda(lambda, call.Arguments, frame, target.Closure, steps); return; }
        // The forbidden member is named at the method group, so its own finding describes the call made here.
        var group = target.Origin;
        if (!InSource(target.Method))
        {
            foreach (var finding in Findings(OriginOf(target))) if (finding.Id == "FC012") Add(finding, target.Method, steps[..^1], group.Site);
            return;
        }
        if (target.Method is { IsVirtual: true } or { IsAbstract: true } or { IsOverride: true } ||
            !bodies.TryGetValue(Discovery.Key(target.Method), out var body)) { Skip("delegate target without a readable body", call.Syntax); return; }
        var next = new Frame { ThisExternal = false, Root = body.Operation };
        if (body.Symbol.MethodKind == MethodKind.LocalFunction || !target.Method.IsStatic) Skip("receiver or captures of a method group", call.Syntax);
        if (HasInitializers(body.Symbol.ContainingType, false)) Skip("initializers", call.Syntax);
        foreach (var argument in call.Arguments)
            if (argument.Parameter is { } p) Bind(argument, body.Symbol.Parameters[p.Ordinal], frame, next, path);
        Enter(body, next, steps);
    }

    readonly Dictionary<Target, IOperation> origins = new(ReferenceEqualityComparer.Instance);
    IOperation OriginOf(Target target) => origins[target];

    Target? Resolve(IOperation value, Frame frame)
    {
        value = Strip(value);
        while (value is IDelegateCreationOperation creation) value = Strip(creation.Target);
        Target? found = value switch
        {
            IParameterReferenceOperation p => Rebound(p.Parameter, frame.Root) ? null : frame.Delegates.GetValueOrDefault(p.Parameter),
            ILocalReferenceOperation l => Initial(l.Local, frame.Root) is { } initial ? Resolve(initial, frame) : null,
            IMethodReferenceOperation m => new(m.Method, null, new("method group", Display(m.Method), workspace.At(m.Syntax)), frame),
            IAnonymousFunctionOperation f => new(f.Symbol, f, new("lambda", "lambda", workspace.At(f.Syntax)), frame),
            _ => null
        };
        if (found != null) origins.TryAdd(found, value);
        return found;
    }

    void RunLambda(IAnonymousFunctionOperation lambda, IEnumerable<IArgumentOperation> arguments, Frame frame, Frame closure, Step[] steps)
    {
        var key = "lambda@" + lambda.Syntax.SyntaxTree.FilePath + lambda.Syntax.SpanStart;
        if (active.Count >= MaxDepth || !active.Add(key)) { Skip("recursive lambda", lambda.Syntax); return; }
        // Captured variables keep the meaning they have where the lambda was written.
        var next = new Frame { ThisExternal = closure.ThisExternal, ThisStorage = closure.ThisStorage, Root = lambda.Body };
        next.External.UnionWith(closure.External);
        next.ExternalStorage.UnionWith(closure.ExternalStorage);
        foreach (var pair in closure.Delegates)
            if (!Rebound(pair.Key, closure.Root)) next.Delegates[pair.Key] = pair.Value;
        foreach (var argument in arguments)
            if (argument.Parameter is { } p) Bind(argument, lambda.Symbol.Parameters[p.Ordinal], frame, next, steps);
        Visit(lambda.Body, next, steps);
        if (Simple(lambda)) RanLambdas.Add(lambda.Syntax);
        active.Remove(key);
    }

    // The policy trace does not enter a deferred lambda. Its doubt goes away only if there was nothing to find:
    // no captured state, no call into source, no enumeration and no nested function.
    bool Simple(IAnonymousFunctionOperation lambda) => lambda.Body.Descendants().All(o => o switch
    {
        ILocalReferenceOperation l => SymbolEqualityComparer.Default.Equals(l.Local.ContainingSymbol, lambda.Symbol),
        IParameterReferenceOperation p => SymbolEqualityComparer.Default.Equals(p.Parameter.ContainingSymbol, lambda.Symbol),
        IInstanceReferenceOperation or IAnonymousFunctionOperation or ILocalFunctionOperation or ILoopOperation or ISpreadOperation
            or IMethodReferenceOperation => false,
        IInvocationOperation i => i.TargetMethod.MethodKind != MethodKind.DelegateInvoke && !InSource(i.TargetMethod),
        IObjectCreationOperation n => n.Constructor != null && !InSource(n.Constructor),
        IPropertyReferenceOperation p => p.Property.GetMethod is { } get && !InSource(get),
        IFieldReferenceOperation f => !f.Field.IsStatic || f.Field.IsConst || !workspace.Sources.Any(c => c.AssemblyName == f.Field.ContainingAssembly.Identity.Name),
        IBinaryOperation { OperatorMethod: { } m } => !InSource(m),
        IUnaryOperation { OperatorMethod: { } m } => !InSource(m),
        IConversionOperation { OperatorMethod: { } m } => !InSource(m),
        _ => true
    } && Hidden(o) == null && !CH.Architecture.ImplicitCalls.Of(o).Any());

    // A known library call such as Sum runs its lambda before it returns. Select only stores it.
    void RunInline(IInvocationOperation host, IArgumentOperation argument, Frame frame, Step[] path)
    {
        if (Strip(argument.Value) is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } ||
            InSource(host.TargetMethod) || !CH.Architecture.PureApi.IsInline(lambda)) return;
        if (host.TargetMethod.ReturnType.TypeKind == TypeKind.Interface)
        {
            // It runs when somebody enumerates the result. A simple body has nothing to hide until then.
            if (!Simple(lambda)) Skip("lambda in a lazy query", lambda.Syntax);
            return;
        }
        RunLambda(lambda, [], frame, frame, [.. path, new("call", Display(host.TargetMethod), workspace.At(host.Syntax)),
            new("lambda", "lambda", workspace.At(lambda.Syntax))]);
    }

    // ---- Effects ----

    IEnumerable<Diagnostic> Findings(IOperation op) => findings[(op.Syntax.SyntaxTree, op.Syntax.Span)];

    void Record(IOperation op, Frame frame, Step[] path)
    {
        // The analyzer also reports references. Only these kinds do something when they are evaluated.
        ISymbol? symbol = op switch
        {
            IInvocationOperation i => i.TargetMethod,
            IObjectCreationOperation n => n.Constructor,
            IPropertyReferenceOperation p => p.Property,
            IFieldReferenceOperation f => f.Field,
            _ => null
        };
        var write = op switch
        {
            ISimpleAssignmentOperation { IsRef: true } => null, // points the alias elsewhere and stores nothing
            IAssignmentOperation a => a.Target,
            IIncrementOrDecrementOperation i => i.Target,
            _ => null
        };
        if (symbol == null && write == null && op is not (IEventAssignmentOperation or ILockOperation)) return;
        foreach (var finding in Findings(op))
        {
            if (finding.Id != "FC012") continue;
            var text = finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
            var about = text.StartsWith("Non-local write", StringComparison.Ordinal) ? "write"
                : text.StartsWith("External collection", StringComparison.Ordinal) ? "mutation" : "";
            // Strict policy also blocks a write to an object this call just made. Nobody outside can see that one.
            if (about == "write" && (write == null || !ExternalStorage(write, frame))) continue;
            if (about == "mutation" && (op is not IInvocationOperation { Instance: { } list } || !Shared(list, frame))) continue;
            if (about == "" && symbol == null && write != null) continue;
            // A compiler-generated call can share the span of its argument. The finding names the member it is about.
            if (about != "write" && symbol != null && !text.Contains(": " + symbol.ToDisplayString() + ".", StringComparison.Ordinal)) continue;
            Add(finding, symbol, path, workspace.At(op.Syntax));
        }
    }

    void Add(Diagnostic finding, ISymbol? symbol, Step[] path, Site site)
    {
        var text = finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        var category = finding.Properties.GetValueOrDefault("chCategory") ??
            (text.StartsWith("Non-local write", StringComparison.Ordinal) ? "external-write" :
             text.StartsWith("Mutable global", StringComparison.Ordinal) ? "mutable-global-state" : "restricted-operation");
        // A method group names the member and its category is decided by the call that runs it.
        if (category == "restricted-operation" && symbol is IMethodSymbol { Name: "NewGuid" or "CreateVersion7" } && symbol.ContainingType.ToDisplayString() == "System.Guid")
            category = "id-generation";
        var effect = new Effect(category, symbol == null ? text.Split(". ")[0] : Display(symbol), finding.Id, [.. path, new("effect", category, site)]);
        if (!Effects.Any(e => e.Category == effect.Category && e.Path.SequenceEqual(effect.Path))) Effects.Add(effect);
    }

    // ---- Ownership ----

    /// <summary>True when the caller of the marked method can also reach the object this expression refers to.</summary>
    static bool Shared(IOperation value, Frame frame)
    {
        value = Strip(value);
        return value switch
        {
            IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } => frame.ThisExternal,
            IParameterReferenceOperation p => frame.External.Contains(p.Parameter) && !Rebound(p.Parameter, frame.Root),
            ILocalReferenceOperation l => Element(l.Local, frame.Root) is { } source ? Shared(source, frame)
                : Initial(l.Local, frame.Root) is { } initial && Shared(initial, frame),
            IFieldReferenceOperation { Field.IsStatic: true } => true,
            IFieldReferenceOperation { Instance: { } owner } f => !Replaced(f.Field, frame.Root) && Shared(owner, frame),
            IPropertyReferenceOperation { Property: { IsIndexer: false } p } r when IsAutomatic(p) =>
                p.IsStatic || r.Instance != null && !Replaced(p, frame.Root) && Shared(r.Instance, frame),
            IArrayElementReferenceOperation e => Shared(e.ArrayReference, frame),
            _ => false
        };
    }

    /// <summary>True when assigning to this target changes storage outside the marked call.</summary>
    static bool ExternalStorage(IOperation target, Frame frame)
    {
        target = Strip(target);
        return target switch
        {
            IMemberReferenceOperation { Instance: null, Member: IFieldSymbol or IPropertySymbol } => true,
            // A struct is stored inside its container, so follow it there. A class instance is reached through a reference.
            IMemberReferenceOperation { Instance: { } owner, Member: IFieldSymbol or IPropertySymbol } =>
                owner.Type is { IsValueType: true } ? Place(owner, frame) : Shared(owner, frame),
            IArrayElementReferenceOperation e => Shared(e.ArrayReference, frame),
            IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } => frame.ThisStorage,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref } p => frame.ExternalStorage.Contains(p.Parameter) && !Redirected(p.Parameter, frame.Root),
            _ => false
        };
    }

    // Where a struct lives when something is done to it. A property or a read-only field hands out a copy.
    static bool Place(IOperation value, Frame frame) => Strip(value) is not (IPropertyReferenceOperation or IFieldReferenceOperation { Field.IsReadOnly: true }) &&
        ExternalStorage(value, frame);

    static IOperation Top(IOperation op)
    {
        while (op.Parent != null) op = op.Parent;
        return op;
    }

    // After o.Items = new() the member no longer has to refer to the caller's object.
    static bool Replaced(ISymbol member, IOperation root) => Top(root).DescendantsAndSelf().Any(o => o is IMemberReferenceOperation m &&
        SymbolEqualityComparer.Default.Equals(m.Member, member) && MayWrite(o));

    static bool Redirected(IParameterSymbol parameter, IOperation root) => Top(root).DescendantsAndSelf().Any(o =>
        o is ISimpleAssignmentOperation { IsRef: true, Target: IParameterReferenceOperation p } && SymbolEqualityComparer.Default.Equals(p.Parameter, parameter));

    public static bool IsAutomatic(IPropertySymbol property) => property is { IsVirtual: false, IsOverride: false, IsAbstract: false } &&
        property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property)) &&
        // An accessor that uses the field keyword has a backing field and code of its own.
        property.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<PropertyDeclarationSyntax>().All(p => p.ExpressionBody == null &&
            (p.AccessorList?.Accessors.All(a => a.Body == null && a.ExpressionBody == null) ?? true));

    static IOperation Strip(IOperation value)
    {
        while (true)
        {
            if (value is IConversionOperation { OperatorMethod: null } c && c.Conversion is { IsUserDefined: false } && (c.Conversion.IsIdentity || c.Conversion.IsReference))
                value = c.Operand;
            else if (value is IParenthesizedOperation p) value = p.Operand;
            else return value;
        }
    }

    // The value of a local that is assigned exactly once, where it is declared.
    static IOperation? Initial(ILocalSymbol local, IOperation root)
    {
        if (local.RefKind != RefKind.None) return null;
        while (root.Parent != null) root = root.Parent;
        return root.DescendantsAndSelf().Any(o => o is ILocalReferenceOperation l && SymbolEqualityComparer.Default.Equals(l.Local, local) && MayWrite(o)) ? null
            : root.DescendantsAndSelf().OfType<IVariableDeclaratorOperation>().FirstOrDefault(d => SymbolEqualityComparer.Default.Equals(d.Symbol, local))
                ?.GetVariableInitializer()?.Value;
    }

    // The collection behind a foreach variable. Its elements are as visible as the collection.
    static IOperation? Element(ILocalSymbol local, IOperation root)
    {
        while (root.Parent != null) root = root.Parent;
        return root.DescendantsAndSelf().OfType<IForEachLoopOperation>().FirstOrDefault(f => f.LoopControlVariable is IVariableDeclaratorOperation d &&
            SymbolEqualityComparer.Default.Equals(d.Symbol, local))?.Collection;
    }

    static bool Rebound(IParameterSymbol parameter, IOperation root)
    {
        while (root.Parent != null) root = root.Parent;
        return root.DescendantsAndSelf().Any(o => o is IParameterReferenceOperation p && SymbolEqualityComparer.Default.Equals(p.Parameter, parameter) && MayWrite(o));
    }

    static bool MayWrite(IOperation op)
    {
        while (op.Parent is ITupleOperation or IParenthesizedOperation or IConditionalOperation { IsRef: true }) op = op.Parent;
        return op.Parent is IAssignmentOperation a && (a.Target == op || a is ISimpleAssignmentOperation { IsRef: true })
            // A method can change the struct it is called on.
            || op.Type is { IsValueType: true } && op.Parent is IInvocationOperation { TargetMethod: { IsReadOnly: false, ContainingType.SpecialType: SpecialType.None } } call &&
                call.Instance == op && ChangesItself(call.TargetMethod, call.SemanticModel!.Compilation)
            || op.Parent is IIncrementOrDecrementOperation or IAddressOfOperation
                or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
                or IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None } };
    }

    // Conservative: a method that is not visible here, or that calls another method on this, may assign a field.
    static bool ChangesItself(IMethodSymbol method, Compilation compilation) =>
        method.OriginalDefinition.DeclaringSyntaxReferences is not [var only] || !compilation.ContainsSyntaxTree(only.SyntaxTree) ||
        compilation.GetSemanticModel(only.SyntaxTree).GetOperation(only.GetSyntax()) is not { } body || body.Descendants().Any(o =>
            o is IInstanceReferenceOperation { Parent: IInvocationOperation or IArgumentOperation or IAssignmentOperation } ||
            o is IMemberReferenceOperation { Instance: IInstanceReferenceOperation } && MayWrite(o));

    // ---- Reachability ----

    bool Live(StatementSyntax statement, IOperation op)
    {
        if (statement is LocalFunctionStatementSyntax) return true;
        // The flow analysis of one statement does not count a jump into it from outside.
        if (statement.AncestorsAndSelf().LastOrDefault(n => n is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax) is { } member &&
            member.DescendantNodes().Any(n => n is LabeledStatementSyntax)) return true;
        if (live.TryGetValue(statement, out var known)) return known;
        var flow = op.SemanticModel!.AnalyzeControlFlow(statement);
        return live[statement] = !flow!.Succeeded || flow.StartPointIsReachable;
    }

    // The compiler drops a call to a [Conditional] method, with its arguments, unless a symbol is defined.
    static bool Omitted(IInvocationOperation call)
    {
        var symbols = call.TargetMethod.GetAttributes().Where(a => a.AttributeClass?.ToDisplayString() == "System.Diagnostics.ConditionalAttribute")
            .Select(a => a.ConstructorArguments[0].Value as string).ToArray();
        return symbols.Length > 0 && !symbols.Intersect(Defined(call.Syntax.SyntaxTree)).Any();
    }

    // #define and #undef come before any code, so they hold for the whole file.
    static HashSet<string?> Defined(SyntaxTree tree)
    {
        var names = tree.Options.PreprocessorSymbolNames.ToHashSet<string?>();
        for (var d = ((CSharpSyntaxNode)tree.GetRoot()).GetFirstDirective(); d != null; d = d.GetNextDirective())
            if (d is DefineDirectiveTriviaSyntax { IsActive: true } on) names.Add(on.Name.ValueText);
            else if (d is UndefDirectiveTriviaSyntax { IsActive: true } off) names.Remove(off.Name.ValueText);
        return names;
    }

    // No code runs here beyond the initializers, which are checked separately.
    bool Trivial(IMethodSymbol method) => method.AssociatedSymbol is IPropertySymbol p ? IsAutomatic(p) :
        method.MethodKind == MethodKind.Constructor && method.ContainingType.BaseType?.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType &&
        (method.IsImplicitlyDeclared || method.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax)) &&
        !(method.ContainingType.IsRecord && method.IsImplicitlyDeclared && method.Parameters.Length > 0) && !HasInitializers(method.ContainingType, true);

    // Initializers that need more than the analyzer's own findings. The policy trace reports those findings.
    bool HasInitializers(INamedTypeSymbol type, bool instance)
    {
        if (type.StaticConstructors.Any(c => !c.IsImplicitlyDeclared)) return true;
        foreach (var declaration in type.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<TypeDeclarationSyntax>())
            foreach (var member in declaration.Members)
            {
                EqualsValueClauseSyntax?[] values = member switch
                {
                    FieldDeclarationSyntax f when !f.Modifiers.Any(SyntaxKind.ConstKeyword) && (instance || f.Modifiers.Any(SyntaxKind.StaticKeyword)) =>
                        [.. f.Declaration.Variables.Select(v => v.Initializer)],
                    PropertyDeclarationSyntax p when instance || p.Modifiers.Any(SyntaxKind.StaticKeyword) => [p.Initializer],
                    _ => []
                };
                foreach (var value in values.OfType<EqualsValueClauseSyntax>())
                    if (workspace.Sources.First(c => c.ContainsSyntaxTree(value.SyntaxTree)).GetSemanticModel(value.SyntaxTree).GetOperation(value.Value) is not { } op ||
                        !op.DescendantsAndSelf().All(Plain)) return true;
            }
        return false;
    }

    bool Plain(IOperation op) => Hidden(op) == null && !Findings(op).Any() && !CH.Architecture.ImplicitCalls.Of(op).Any(c => InSource(c.Method)) && op switch
    {
        IAnonymousFunctionOperation or IMethodReferenceOperation or ILoopOperation => false,
        IInvocationOperation i => !InSource(i.TargetMethod),
        IObjectCreationOperation n => n.Constructor != null && !InSource(n.Constructor),
        IPropertyReferenceOperation p => p.Property.GetMethod is { } get && !InSource(get),
        IBinaryOperation { OperatorMethod: { } m } => !InSource(m),
        IUnaryOperation { OperatorMethod: { } m } => !InSource(m),
        IConversionOperation { OperatorMethod: { } m } => !InSource(m),
        _ => true
    };

    static string Display(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
}
