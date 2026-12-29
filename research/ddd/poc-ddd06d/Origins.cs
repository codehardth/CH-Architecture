using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Follow a new child from its creation to one Add call. Any use that could retain it elsewhere stops the proof.
internal sealed partial class Collections
{
    sealed record Origin(IOperation Value, IObjectCreationOperation[] Created, IOperation[] Returned);

    static readonly Origin[] None = [];

    Origin[] Origins(IOperation value, string child, HashSet<ISymbol> visited)
    {
        value = Unwrap(value);
        if (value is ILocalReferenceOperation local)
        {
            if (Initializer(local, out var unstable) is not { } source || unstable || Repeats(local, local.Local) ||
                Uses(local, local.Local) is not { } returned) return None;
            return Created(source, child) is { Length:> 0 } created ? [new(Unwrap(source), created, returned)] : None;
        }
        if (value is IParameterReferenceOperation parameter) return Callers(parameter, child, visited);
        return Created(value, child) is { Length:> 0 } direct ? [new(value, direct, [])] : None;
    }

    // A private method can receive the child when every call in the type supplies a new one.
    Origin[] Callers(IParameterReferenceOperation use, string child, HashSet<ISymbol> visited)
    {
        var parameter = use.Parameter;
        if (parameter is not { RefKind:RefKind.None, IsParams:false, ContainingSymbol:IMethodSymbol
                { MethodKind:MethodKind.Ordinary, DeclaredAccessibility:Accessibility.Private, IsGenericMethod:false } method } ||
            method.PartialDefinitionPart != null || method.PartialImplementationPart != null || !visited.Add(method) ||
            Deferred(use.Syntax) || Repeats(use, parameter) || Uses(use, parameter) is not { } returned) return None;
        var result = new List<Origin>();
        foreach (var reference in method.ContainingType.DeclaringSyntaxReferences)
        foreach (var name in reference.GetSyntax().DescendantNodes().OfType<SimpleNameSyntax>())
        {
            if (name.Identifier.ValueText != method.Name || !models.TryGetValue(name.SyntaxTree, out var model) ||
                !Same(model.GetSymbolInfo(name).Symbol, method)) continue;
            // A method group can be invoked with any child.
            var target = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : (SyntaxNode)name;
            if (target.Parent is not InvocationExpressionSyntax syntax || syntax.Expression != target ||
                model.GetOperation(syntax) is not IInvocationOperation call ||
                call.Arguments.FirstOrDefault(a => Same(a.Parameter, parameter)) is not { } argument ||
                Origins(argument.Value, child, visited) is not { Length:> 0 } origins) return None;
            result.AddRange(origins);
        }
        return result.Select(o => o with { Returned = [..o.Returned, ..returned] }).ToArray();
    }

    IObjectCreationOperation[] Created(IOperation value, string child)
    {
        value = Unwrap(value);
        if (value is IObjectCreationOperation { Type:INamedTypeSymbol type } creation)
            return Extract.Key(type) == child ? [creation] : [];
        if (value is not IInvocationOperation { TargetMethod: { IsStatic:true, IsAbstract:false, IsVirtual:false } factory } ||
            Body(factory) is not { } body) return [];
        // Guards may throw. Every ordinary return must supply its own new child.
        var results = new List<IObjectCreationOperation>();
        foreach (var exit in body.DescendantsAndSelf().OfType<IReturnOperation>().Where(r => !Nested(r, body)))
        {
            if (exit.Kind != OperationKind.Return || exit.ReturnedValue is not { } returned) return [];
            returned = Unwrap(returned);
            if (returned is ILocalReferenceOperation local)
            {
                if (Initializer(local, out var unstable) is not { } source || unstable ||
                    Uses(local, local.Local) == null) return [];
                returned = Unwrap(source);
            }
            if (returned is not IObjectCreationOperation { Type:INamedTypeSymbol result } created ||
                Extract.Key(result) != child) return [];
            results.Add(created);
        }
        return results.ToArray();
    }

    // Returns the references handed back to the caller, or null when another use could retain the child.
    IOperation[]? Uses(IOperation allowed, ISymbol symbol)
    {
        var returned = new List<IOperation>();
        foreach (var use in Root(allowed).DescendantsAndSelf().Where(o => o.Syntax != allowed.Syntax && Same(Reference(o), symbol)))
        {
            if (Deferred(use.Syntax)) return null;
            var parent = use.Parent;
            while (parent is IConversionOperation { OperatorMethod:null }) parent = parent.Parent;
            if (parent is IReturnOperation { Kind:OperationKind.Return }) returned.Add(use);
            else if (!Stays(use, new(SymbolEqualityComparer.Default))) return null;
        }
        return returned.ToArray();
    }

    // Reading, setting or calling a member is safe when that member cannot hand out its own instance.
    bool Stays(IOperation instance, HashSet<ISymbol> visited) => instance.Parent switch
    {
        IFieldReferenceOperation f => f.Instance == instance,
        IPropertyReferenceOperation p when p.Instance == instance =>
            new[] { p.Property.GetMethod, p.Property.SetMethod }.All(m => m == null || StaysInside(m, visited)),
        IInvocationOperation call when call.Instance == instance => StaysInside(call.TargetMethod, visited),
        _ => false
    };

    bool StaysInside(IMethodSymbol method, HashSet<ISymbol> visited)
    {
        if (method.IsVirtual || method.IsOverride || method.IsAbstract || method.IsExtern) return false;
        method = method.OriginalDefinition;
        if (!visited.Add(method)) return true;
        // Automatic accessors only touch their own storage.
        if (method.AssociatedSymbol is IPropertySymbol property && property.Locations.Any(l => l.IsInSource) &&
            (method.IsImplicitlyDeclared || method.DeclaringSyntaxReferences is
                [var accessor] && accessor.GetSyntax() is AccessorDeclarationSyntax { Body:null, ExpressionBody:null })) return true;
        return Body(method) is { } body && body.DescendantsAndSelf().OfType<IInstanceReferenceOperation>()
            .Where(i => i.ReferenceKind == InstanceReferenceKind.ContainingTypeInstance)
            .All(i => !Deferred(i.Syntax) && Stays(i, visited));
    }

    IOperation? Body(IMethodSymbol method) => method.DeclaringSyntaxReferences is [var reference] &&
        models.TryGetValue(reference.SyntaxTree, out var model) ? model.GetOperation(reference.GetSyntax()) : null;

    // A list on an owner created in the same method belongs to that new owner.
    static bool NewOwner(IOperation? instance, IFieldSymbol field) => instance is ILocalReferenceOperation local &&
        Initializer(local, out var unstable) is { } source && !unstable &&
        Unwrap(source) is IObjectCreationOperation creation && Same(creation.Type, field.ContainingType);

    // One creation must reach one Add. A loop between them could add the same child again.
    static bool Repeats(IOperation use, ISymbol symbol)
    {
        bool Declares(IOperation node) =>
            node.DescendantsAndSelf().OfType<IVariableDeclaratorOperation>().Any(d => Same(d.Symbol, symbol));
        if (Root(use).DescendantsAndSelf().Any(o => o is IBranchOperation { BranchKind:BranchKind.GoTo })) return true;
        for (var node = use.Parent; node != null; node = node.Parent)
            if (node is ILoopOperation loop && !Declares(loop.Body)) return true;
        return false;
    }

    static ISymbol? Reference(IOperation node) => node switch
    {
        ILocalReferenceOperation l => l.Local,
        IParameterReferenceOperation p => p.Parameter,
        _ => null
    };

    static IOperation Root(IOperation node)
    {
        while (node.Parent != null) node = node.Parent;
        return node;
    }

    static IOperation Unwrap(IOperation value)
    {
        while (value is IConversionOperation { OperatorMethod:null, IsImplicit:true } convert) value = convert.Operand;
        return value;
    }

    static bool Nested(IOperation node, IOperation body)
    {
        for (var parent = node.Parent; parent != null && parent != body; parent = parent.Parent)
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation) return true;
        return false;
    }
}
