using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Architecture.Discovery;

// Follow a new child from its creation to one Add call. Any use that could retain it elsewhere stops the proof.
// POC-DDD06D measured these rules on two private solutions.
internal sealed partial class Reader
{
    private readonly Dictionary<SyntaxTree, SemanticModel> models = [];
    private string obstacle = "unknown-child";

    private sealed record Origin(IOperation Value, IObjectCreationOperation[] Created, IOperation[] Returned);

    private static readonly Origin[] None = [];

    // Remember why a proof stopped, so the report can name the reason.
    private Origin[] Stop(string reason)
    {
        obstacle = reason;
        return None;
    }

    private Origin[] Origins(IOperation value, ITypeSymbol child, HashSet<ISymbol> visited)
    {
        value = Unwrap(value);
        if (value is ILocalReferenceOperation local)
        {
            if (Initializer(local) is not { } source) return None;
            if (Repeats(local, local.Local)) return Stop("reused-child");
            if (Uses(local, local.Local) is not { } returned) return Stop("retained-child");
            // A private method returns the child to code in the same type, which this proof does not read.
            if (returned.Length > 0 && Model(local.Syntax.SyntaxTree).GetEnclosingSymbol(local.Syntax.SpanStart, cancel)
                is { DeclaredAccessibility: Accessibility.Private }) return Stop("retained-child");
            return Created(source, child) is { Length: > 0 } created ? [new(Unwrap(source), created, returned)] : None;
        }
        if (value is IParameterReferenceOperation parameter) return Callers(parameter, child, visited);
        return Created(value, child) is { Length: > 0 } direct ? [new(value, direct, [])] : None;
    }

    // A private method can receive the child when every call in the type supplies a new one.
    private Origin[] Callers(IParameterReferenceOperation use, ITypeSymbol child, HashSet<ISymbol> visited)
    {
        var parameter = use.Parameter;
        if (parameter is not { RefKind: RefKind.None, IsParams: false, ContainingSymbol: IMethodSymbol
                { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Private, IsGenericMethod: false } method } ||
            method.PartialDefinitionPart != null || method.PartialImplementationPart != null ||
            // A collection initializer calls Add without naming it.
            method.Name == "Add" && method.ContainingType.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable))
            return Stop("caller-supplied");
        if (!visited.Add(method)) return None;
        // An iterator runs again on each enumeration with the same argument.
        if (Function(use) != null || Repeats(use, parameter) || Body(method) is not { } body || body.DescendantsAndSelf()
            .Any(o => o.Kind is OperationKind.YieldReturn or OperationKind.YieldBreak)) return Stop("reused-child");
        if (Uses(use, parameter) is not { } returned) return Stop("retained-child");
        var result = new List<Origin>();
        foreach (var name in method.ContainingType.DeclaringSyntaxReferences
            .SelectMany(r => r.GetSyntax(cancel).DescendantNodes()).OfType<SimpleNameSyntax>())
        {
            if (name.Identifier.ValueText != method.Name) continue;
            if (name.Ancestors().OfType<InvocationExpressionSyntax>().Any(i =>
                i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" } && Model(i.SyntaxTree).GetOperation(i, cancel) is INameOfOperation)) continue;
            var bound = Model(name.SyntaxTree).GetSymbolInfo(name, cancel).Symbol;
            // A dynamic call picks its method at run time and can pass any child.
            if (bound == null) return None;
            if (!Same(bound, method)) continue;
            // A method group can be invoked with any child.
            var target = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : (SyntaxNode)name;
            if (target.Parent is not InvocationExpressionSyntax syntax || syntax.Expression != target ||
                Model(syntax.SyntaxTree).GetOperation(syntax, cancel) is not IInvocationOperation call ||
                call.Arguments.FirstOrDefault(a => Same(a.Parameter, parameter)) is not { } argument ||
                Origins(argument.Value, child, visited) is not { Length: > 0 } origins) return None;
            // Follow a returned child no further than a method that hands it to a caller outside the type.
            if (returned.Length > 0 && call.Parent is not IExpressionStatementOperation && !(call.Parent is IReturnOperation && Function(call) == null &&
                Model(syntax.SyntaxTree).GetEnclosingSymbol(syntax.SpanStart, cancel) is IMethodSymbol { DeclaredAccessibility: not Accessibility.Private }))
                return Stop("retained-child");
            result.AddRange(origins);
        }
        return result.Select(o => o with { Returned = [.. o.Returned, .. returned] }).ToArray();
    }

    private IObjectCreationOperation[] Created(IOperation value, ITypeSymbol child)
    {
        value = Unwrap(value);
        if (value is IObjectCreationOperation { Type: INamedTypeSymbol type } creation)
            return Same(type, child) && Contained(creation) ? [creation] : [];
        if (value is not IInvocationOperation { TargetMethod: { IsAbstract: false, IsVirtual: false, IsOverride: false } factory } ||
            Body(factory) is not { } body) return [];
        // Guards may throw. Every ordinary return must supply its own new child.
        var results = new List<IObjectCreationOperation>();
        foreach (var exit in body.DescendantsAndSelf().OfType<IReturnOperation>().Where(r => !Nested(r, body)))
        {
            if (exit.Kind != OperationKind.Return || exit.ReturnedValue is not { } returned) return [];
            returned = Unwrap(returned);
            if (returned is ILocalReferenceOperation local)
            {
                if (Initializer(local) is not { } source ||
                    Uses(local, local.Local) == null) return [];
                returned = Unwrap(source);
            }
            if (returned is not IObjectCreationOperation { Type: INamedTypeSymbol result } created ||
                !Same(result, child) || !Contained(created)) return [];
            results.Add(created);
        }
        return results.ToArray();
    }

    // An object initializer can run a setter that shares the new child.
    private bool Contained(IObjectCreationOperation creation)
    {
        if (creation.Initializer == null || creation.Initializer.Initializers.All(i => i switch
            {
                ISimpleAssignmentOperation { Target: IFieldReferenceOperation } => true,
                ISimpleAssignmentOperation { Target: IPropertyReferenceOperation p } => Quiet(Accessor(p.Property, set: true)),
                IMemberInitializerOperation { InitializedMember: IFieldReferenceOperation } => true,
                IMemberInitializerOperation { InitializedMember: IPropertyReferenceOperation p } => Quiet(Accessor(p.Property, set: false)),
                _ => false
            })) return true;
        obstacle = "retained-child";
        return false;

        // A creation fixes the exact type, so a virtual accessor has a known target. Compiled code cannot be read.
        bool Quiet(IMethodSymbol? accessor) => accessor == null || !accessor.ContainingType.Locations.Any(l => l.IsInSource) ||
            StaysInside(accessor, new(SymbolEqualityComparer.Default), exact: true);
    }

    // Returns the references handed back to the caller, or null when another use could retain the child.
    // The proof accepts only a creation of the element type itself, so its virtual members have known targets.
    private IOperation[]? Uses(IOperation allowed, ISymbol symbol)
    {
        var returned = new List<IOperation>();
        foreach (var use in Root(allowed).DescendantsAndSelf().Where(o => o.Syntax != allowed.Syntax && Same(Reference(o), symbol)))
        {
            if (Function(use) != Function(allowed))
            {
                // A lambda may read a plain value from the child. It must not get hold of the child or change it.
                if (use.Parent is IFieldReferenceOperation or IPropertyReferenceOperation &&
                    use.Parent.Type is { IsValueType: true } or { SpecialType: SpecialType.System_String } &&
                    use.Parent.Parent is not (IAssignmentOperation or IIncrementOrDecrementOperation or ITupleOperation
                        or IArgumentOperation { Parameter.RefKind: not RefKind.None } or IMemberReferenceOperation) &&
                    Stays(use, new(SymbolEqualityComparer.Default), exact: true)) continue;
                return null;
            }
            var parent = use.Parent;
            while (parent is IConversionOperation { OperatorMethod: null }) parent = parent.Parent;
            if (parent is INameOfOperation or IBinaryOperation { OperatorMethod: null, OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals }
                or IIsPatternOperation { Pattern: IConstantPatternOperation or INegatedPatternOperation { Pattern: IConstantPatternOperation } }) continue;
            // A lambda or query hands its result to code that is not followed here.
            if (parent is IReturnOperation { Kind: OperationKind.Return } && Function(use) == null) returned.Add(use);
            else if (parent is IArgumentOperation { Parent: IInvocationOperation { TargetMethod: { Name: "ThrowIfNull",
                ContainingType: { Name: "ArgumentNullException", ContainingAssembly: var library } } } } &&
                !Same(library, compilation.Assembly)) continue;
            else if (!Stays(use, new(SymbolEqualityComparer.Default), exact: true)) return null;
        }
        return returned.ToArray();
    }

    // Reading, setting or calling a member is safe when that member cannot hand out its own instance.
    private bool Stays(IOperation instance, HashSet<ISymbol> visited, bool exact = false) => instance.Parent switch
    {
        IFieldReferenceOperation f => f.Instance == instance,
        // An extension member receives the instance as an ordinary value and can store it.
        IMemberReferenceOperation m when !Inherits(instance.Type, m.Member.ContainingType) => false,
        IInvocationOperation call when !Inherits(instance.Type, call.TargetMethod.ContainingType) => false,
        IPropertyReferenceOperation p when p.Instance == instance =>
            new[] { Accessor(p.Property, set: false), Accessor(p.Property, set: true) }.All(m => m == null || StaysInside(m, visited, exact)),
        IInvocationOperation call when call.Instance == instance => StaysInside(call.TargetMethod, visited, exact),
        _ => false
    };

    // An override can declare one accessor and inherit the other.
    private static IMethodSymbol? Accessor(IPropertySymbol? property, bool set)
    {
        for (; property != null; property = property.OverriddenProperty)
            if ((set ? property.SetMethod : property.GetMethod) is { } accessor) return accessor;
        return null;
    }

    private static bool Inherits(ITypeSymbol? type, INamedTypeSymbol ancestor)
    {
        for (; type != null; type = type.BaseType) if (Same(type, ancestor)) return true;
        return false;
    }

    private bool StaysInside(IMethodSymbol method, HashSet<ISymbol> visited, bool exact = false)
    {
        if (!exact && (method.IsVirtual || method.IsOverride) || method.IsAbstract || method.IsExtern) return false;
        method = method.OriginalDefinition;
        if (!visited.Add(method)) return true;
        // Automatic accessors only touch their own storage. A partial property is implemented elsewhere.
        if (method.AssociatedSymbol is IPropertySymbol property && property.Locations.Any(l => l.IsInSource) &&
            (method.IsImplicitlyDeclared || method.DeclaringSyntaxReferences is
                [var accessor] && accessor.GetSyntax(cancel) is AccessorDeclarationSyntax { Body: null, ExpressionBody: null,
                    Parent.Parent: PropertyDeclarationSyntax declared } && !declared.Modifiers.Any(SyntaxKind.PartialKeyword))) return true;
        return Body(method) is { } body && body.DescendantsAndSelf().OfType<IInstanceReferenceOperation>()
            .Where(i => i.ReferenceKind == InstanceReferenceKind.ContainingTypeInstance)
            .All(i => Function(i) == null && Stays(i, visited));
    }

    private IOperation? Body(IMethodSymbol method) => method.DeclaringSyntaxReferences is [var reference] &&
        compilation.ContainsSyntaxTree(reference.SyntaxTree) ? Model(reference.SyntaxTree).GetOperation(reference.GetSyntax(cancel), cancel) : null;

    private SemanticModel Model(SyntaxTree tree) =>
        models.TryGetValue(tree, out var model) ? model : models[tree] = compilation.GetSemanticModel(tree);

    // A list on an owner created in the same method belongs to that new owner.
    private static bool NewOwner(IFieldReferenceOperation field) => field.Instance is ILocalReferenceOperation local &&
        Initializer(local) is { } source &&
        Unwrap(source) is IObjectCreationOperation creation && Same(creation.Type, field.Field.ContainingType);

    // One creation must reach one Add. A loop between them could add the same child again.
    private static bool Repeats(IOperation use, ISymbol symbol)
    {
        bool Declares(IOperation node) =>
            node.DescendantsAndSelf().OfType<IVariableDeclaratorOperation>().Any(d => Same(d.Symbol, symbol));
        if (Root(use).DescendantsAndSelf().Any(o => o is IBranchOperation { BranchKind: BranchKind.GoTo })) return true;
        for (var node = use.Parent; node != null; node = node.Parent)
            if (node is ILoopOperation loop && !Declares(loop.Body)) return true;
        return false;
    }

    private static ISymbol? Reference(IOperation node) => node switch
    {
        ILocalReferenceOperation l => l.Local,
        IParameterReferenceOperation p => p.Parameter,
        _ => null
    };

    private static IOperation Root(IOperation node)
    {
        while (node.Parent != null) node = node.Parent;
        return node;
    }

    private static IOperation Unwrap(IOperation value)
    {
        while (value is IConversionOperation { OperatorMethod: null, IsImplicit: true } convert) value = convert.Operand;
        return value;
    }

    private static bool Nested(IOperation node, IOperation body)
    {
        for (var parent = node.Parent; parent != null && parent != body; parent = parent.Parent)
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation) return true;
        return false;
    }

    // The lambda, local function or query clause that contains the operation. Null means the member itself.
    private static IOperation? Function(IOperation? node)
    {
        while (node is not (null or IAnonymousFunctionOperation or ILocalFunctionOperation { Parent: not null })) node = node.Parent;
        return node;
    }

    // The value of a local that is assigned once and used here in the function that declares it.
    private static IOperation? Initializer(ILocalReferenceOperation local)
    {
        if (local.Local.RefKind != RefKind.None) return null;
        var nodes = Root(local).DescendantsAndSelf().ToArray();
        if (nodes.OfType<IVariableDeclaratorOperation>().FirstOrDefault(d => Same(d.Symbol, local.Local)) is not { } declared ||
            Function(local) != Function(declared)) return null;
        return nodes.OfType<ILocalReferenceOperation>().Where(u => Same(u.Local, local.Local)).Any(u =>
            u.Parent is ITupleOperation or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } ||
            u.Parent is IAssignmentOperation a && a.Target == u ||
            u.Syntax.Ancestors().Any(n => n is RefExpressionSyntax)) ? null : declared.GetVariableInitializer()?.Value;
    }
}
