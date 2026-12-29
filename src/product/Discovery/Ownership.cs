using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Architecture.Discovery;

internal sealed partial class Reader
{
    private readonly Dictionary<ISymbol, List<Fact>> fields = new(SymbolEqualityComparer.Default);

    private void Fields(INamedTypeSymbol owner)
    {
        // An in-memory repository stores aggregates. It does not own them. A holder with an identity
        // or a marker can be an aggregate itself, so its lists stay in the ownership graph.
        var facts = types[owner];
        var stored = facts.Any(f => f.Kind is "identity" or "declared" or "convention" or "entity-marker" or "mapping") ? []
            : owner.AllInterfaces.SelectMany(i => Lifecycles(i).Select(m => m.Parameters[0].Type)).ToHashSet(SymbolEqualityComparer.Default);
        foreach (var field in owner.GetMembers().OfType<IFieldSymbol>())
        {
            if (field is not { IsReadOnly: true, IsStatic: false, DeclaredAccessibility: Accessibility.Private,
                    Type: INamedTypeSymbol { TypeArguments: [INamedTypeSymbol child] } list } ||
                !Same(list.OriginalDefinition, compilation.GetTypeByMetadataName("System.Collections.Generic.List`1")) ||
                list.ContainingAssembly.Name is not ("System.Collections" or "System.Private.CoreLib" or "mscorlib") ||
                Same(list.ContainingAssembly, compilation.Assembly) || child.TypeKind != TypeKind.Class ||
                field.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax(cancel) is not VariableDeclaratorSyntax v) continue;
            if (stored.Contains(child))
            {
                facts.Add(At("storage", Key(child), v.Identifier.GetLocation()));
                continue;
            }
            var fresh = v.Initializer?.Value is { } value && compilation.GetSemanticModel(v.SyntaxTree)
                .GetOperation(value, cancel) is IObjectCreationOperation { Initializer: null, Arguments: [] }
                    or ICollectionExpressionOperation { Elements: [] };
            fields.Add(field, [At(fresh ? "fresh-list" : "unknown-list", Key(child), v.Identifier.GetLocation())]);
        }
    }

    private void Observe(IFieldReferenceOperation field)
    {
        if (!fields.TryGetValue(field.Field, out var facts)) return;
        var site = field.Syntax.GetLocation();
        if (field.Instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance })
        {
            if (field.Parent is IPropertyReferenceOperation { Property.Name: "Count" }) return;
            if (field.Parent is IInvocationOperation call && call.Instance == field)
            {
                if (call.TargetMethod.Name is "AsReadOnly" or "ToArray")
                {
                    facts.Add(At(call.TargetMethod.Name == "AsReadOnly" ? "read-only-view" : "shallow-copy",
                        Name(call.TargetMethod), site));
                    return;
                }
                if (call is { TargetMethod.Name: "Add", Arguments: [var argument] } && FreshChild(argument.Value, facts))
                {
                    facts.Add(At("insert", Name(call.TargetMethod), site));
                    return;
                }
            }
        }
        // Includes aliases, direct exposure, writes via an indexer and constructor reassignments.
        facts.Add(At("unresolved-use", Name(field.Field), site));
    }

    private bool FreshChild(IOperation value, List<Fact> facts)
    {
        if (value is ILocalReferenceOperation local)
        {
            var body = value;
            while (body.Parent != null) body = body.Parent;
            if (local.Local.RefKind != RefKind.None ||
                body.DescendantsAndSelf().OfType<ILocalReferenceOperation>().Count(l => Same(l.Local, local.Local)) != 1 ||
                local.Local.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax(cancel) is not VariableDeclaratorSyntax
                    { Parent.Parent: LocalDeclarationStatementSyntax, Initializer.Value: var expression } ||
                compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, cancel) is not { } initializer) return false;
            // One syntactic use can add the same object repeatedly across a loop or closure boundary.
            if (value.Syntax.Ancestors().TakeWhile(n => !n.Span.Contains(expression.Span)).Any(n =>
                n is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax
                    or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)) return false;
            value = initializer;
        }
        if (value is IInvocationOperation { TargetMethod: { IsStatic: true } factory } call)
        {
            if (factory.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax(cancel) is not MethodDeclarationSyntax method)
                return false;
            var result = method.ExpressionBody?.Expression ??
                (method.Body?.Statements is [ReturnStatementSyntax statement] ? statement.Expression : null);
            if (result == null || compilation.GetSemanticModel(result.SyntaxTree).GetOperation(result, cancel)
                is not IObjectCreationOperation creation || !Same(creation.Type, call.Type)) return false;
            facts.Add(At("factory", Name(factory), call.Syntax.GetLocation()));
            value = creation;
        }
        if (value is not IObjectCreationOperation { Type: { } child }) return false;
        facts.Add(At("allocation", Name(child), value.Syntax.GetLocation()));
        return true;
    }

    private Edge[] Edges() => fields.Select(pair =>
    {
        var child = ((INamedTypeSymbol)((IFieldSymbol)pair.Key).Type).TypeArguments[0];
        var facts = pair.Value;
        var local = types.ContainsKey(child);
        var fresh = local && facts.Any(f => f.Kind == "insert") &&
            !facts.Any(f => f.Kind is "unknown-list" or "unresolved-use");
        // A reference alias can bind an external class with the same name as a local candidate.
        return new Edge(Name(pair.Key.ContainingType), pair.Key.Name, local ? Name(child) : Key(child), fresh, [.. facts]);
    }).OrderBy(e => e.Owner, StringComparer.Ordinal).ThenBy(e => e.Field, StringComparer.Ordinal).ToArray();
}
