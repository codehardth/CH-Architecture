using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PureContracts;

record Step(string Kind, string Member, Site Site);
/// <summary>An operation that runs when the marked method runs. The path starts at the marked method.</summary>
record Effect(string Category, string Operation, string Policy, Step[] Path);
record Body(IMethodSymbol Symbol, IOperation Operation, SyntaxNode Declaration);

/// <summary>
/// Follows what a call to one marked method executes. The product analyzer decides which operations are
/// forbidden. This walk decides whether one of them is reached, and which delegate a call site receives.
/// Anything it cannot follow clears Complete, so that no doubt is set aside on partial evidence.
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
        public bool ThisExternal { get; init; }
        public required IOperation Root { get; init; }
    }

    readonly HashSet<string> active = [];
    readonly Dictionary<SyntaxNode, bool> live = [];
    int operations;

    public List<Effect> Effects { get; } = [];
    public bool Complete { get; private set; } = true;
    /// <summary>Delegate call sites, and whether every visit knew the target.</summary>
    public Dictionary<IOperation, bool> DelegateCalls { get; } = [];
    /// <summary>Lambdas that ran with a body simple enough to need nothing beyond the analyzer's own findings.</summary>
    public HashSet<SyntaxNode> RanLambdas { get; } = [];

    public void Start(Body body, Step[] path)
    {
        var frame = new Frame { ThisExternal = body.Symbol.MethodKind != MethodKind.Constructor, Root = body.Operation };
        for (var m = body.Symbol; m != null; m = m.ContainingSymbol as IMethodSymbol) // a local function sees its parents' parameters
            foreach (var p in m.Parameters) { frame.External.Add(p); frame.ExternalStorage.Add(p); }
        Enter(body, frame, path);
    }

    void Enter(Body body, Frame frame, Step[] path)
    {
        var key = Discovery.Key(body.Symbol);
        // Calling an iterator only creates it. Its body runs when somebody enumerates the result.
        if (body.Operation.Descendants().Any(o => o.Kind is OperationKind.YieldReturn or OperationKind.YieldBreak)) { Complete = false; return; }
        if (active.Count >= MaxDepth || !active.Add(key)) { Complete = false; return; }
        Visit(body.Operation, frame, path);
        active.Remove(key);
    }

    void Visit(IOperation op, Frame frame, Step[] path)
    {
        if (++operations > MaxOperations) { Complete = false; return; }
        // Creating a function value does not run it, and nameof is a constant.
        if (op is INameOfOperation or IAnonymousFunctionOperation || op is ILocalFunctionOperation && op != frame.Root) return;
        if (op.Syntax is StatementSyntax statement && op.Parent != null && !Live(statement, op)) return;
        if (op is IConditionalOperation { Condition.ConstantValue: { HasValue: true, Value: bool known } } choice)
        {
            if ((known ? choice.WhenTrue : choice.WhenFalse) is { } taken) Visit(taken, frame, path);
            return;
        }
        if (op is IInvocationOperation skipped && Omitted(skipped)) return;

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
            case IBinaryOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case IUnaryOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case IConversionOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case IIncrementOrDecrementOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
            case ICompoundAssignmentOperation { OperatorMethod: { } m }: Follow(m, op, null, [], "operator", false, frame, path); break;
        }
        // Disposal, deconstruction, formatting and similar compiler calls into source are left to the policy trace.
        if (CH.Architecture.ImplicitCalls.Of(op).Any(c => InSource(c.Method))) Complete = false;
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
            if (dispatched || !Trivial(method)) Complete = false;
            return;
        }
        // Initializers and static constructors run too, and only the policy trace follows them.
        if (HasInitializers(body.Symbol.ContainingType, method.MethodKind == MethodKind.Constructor)) Complete = false;
        var next = new Frame { ThisExternal = instance != null && Shared(instance, frame), Root = body.Operation };
        if (body.Symbol.MethodKind == MethodKind.LocalFunction)
        {
            next = new Frame { ThisExternal = frame.ThisExternal, Root = body.Operation };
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
            !bodies.TryGetValue(Discovery.Key(target.Method), out var body)) { Complete = false; return; }
        var next = new Frame { ThisExternal = false, Root = body.Operation };
        if (body.Symbol.MethodKind == MethodKind.LocalFunction || !target.Method.IsStatic) Complete = false; // its receiver or captures are not modeled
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
        if (active.Count >= MaxDepth || !active.Add(key)) { Complete = false; return; }
        // Captured variables keep the meaning they have where the lambda was written.
        var next = new Frame { ThisExternal = closure.ThisExternal, Root = lambda.Body };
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
    } && !CH.Architecture.ImplicitCalls.Of(o).Any());

    // A known library call such as Sum runs its lambda before it returns. Select only stores it.
    void RunInline(IInvocationOperation host, IArgumentOperation argument, Frame frame, Step[] path)
    {
        if (Strip(argument.Value) is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } ||
            InSource(host.TargetMethod) || !CH.Architecture.PureApi.IsInline(lambda)) return;
        if (host.TargetMethod.ReturnType.TypeKind == TypeKind.Interface) { Complete = false; return; }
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
            IFieldReferenceOperation { Instance: { } owner } => Shared(owner, frame),
            IPropertyReferenceOperation { Property: { IsIndexer: false } p } r when IsAutomatic(p) => p.IsStatic || r.Instance != null && Shared(r.Instance, frame),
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
                owner.Type is { IsValueType: true } ? ExternalStorage(owner, frame) : Shared(owner, frame),
            IArrayElementReferenceOperation e => Shared(e.ArrayReference, frame),
            IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } => frame.ThisExternal,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref } p => frame.ExternalStorage.Contains(p.Parameter),
            _ => false
        };
    }

    static bool IsAutomatic(IPropertySymbol property) => property is { IsVirtual: false, IsOverride: false, IsAbstract: false } &&
        property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property));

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
            || op.Parent is IIncrementOrDecrementOperation or IAddressOfOperation
                or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
                or IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None } };
    }

    // ---- Reachability ----

    bool Live(StatementSyntax statement, IOperation op)
    {
        if (statement is LocalFunctionStatementSyntax) return true;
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

    static bool Trivial(IMethodSymbol method) => method.AssociatedSymbol is IPropertySymbol p && IsAutomatic(p) ||
        method.MethodKind == MethodKind.Constructor && method.IsImplicitlyDeclared && method.ContainingType.BaseType?.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType
            && !HasInitializers(method.ContainingType, true);

    static bool HasInitializers(INamedTypeSymbol type, bool instance) => type.StaticConstructors.Any(c => !c.IsImplicitlyDeclared) ||
        type.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<TypeDeclarationSyntax>().SelectMany(t => t.Members).Any(m => m switch
        {
            FieldDeclarationSyntax f => !f.Modifiers.Any(SyntaxKind.ConstKeyword) && (instance || f.Modifiers.Any(SyntaxKind.StaticKeyword)) && f.Declaration.Variables.Any(v => v.Initializer != null),
            PropertyDeclarationSyntax p => p.Initializer != null && (instance || p.Modifiers.Any(SyntaxKind.StaticKeyword)),
            _ => false
        });

    static string Display(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
}
