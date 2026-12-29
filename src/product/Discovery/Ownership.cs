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
                Same(list.ContainingAssembly, compilation.Assembly) || child.TypeKind != TypeKind.Class || child.SpecialType is not (SpecialType.None or SpecialType.System_Object) ||
                field.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax(cancel) is not VariableDeclaratorSyntax v) continue;
            if (stored.Contains(child))
            {
                facts.Add(At("storage", Key(child), v.Identifier.GetLocation()));
                continue;
            }
            var fresh = v.Initializer?.Value is { } value && compilation.GetSemanticModel(v.SyntaxTree)
                .GetOperation(value, cancel) is IObjectCreationOperation { Initializer: null, Arguments: [] }
                    or ICollectionExpressionOperation { Elements: [] };
            // A with expression copies the reference, so two owners can share one list.
            if (owner.IsRecord) fresh = false;
            fields.Add(field, [At(fresh ? "fresh-list" : "unknown-list", Key(child), v.Identifier.GetLocation())]);
        }
    }

    private void Observe(IFieldReferenceOperation field)
    {
        if (!fields.TryGetValue(field.Field, out var facts)) return;
        var site = field.Syntax.GetLocation();
        var child = ((INamedTypeSymbol)field.Field.Type).TypeArguments[0];
        IOperation use = field;
        while (use.Parent is IConversionOperation { OperatorMethod: null, Conversion.IsIdentity: true }) use = use.Parent;
        if (use.Parent is IConditionalAccessOperation access && access.Operation == use &&
            access.WhenNotNull.DescendantsAndSelf().OfType<IConditionalAccessInstanceOperation>().FirstOrDefault() is { } receiver) use = receiver;
        // An extension member receives the list as an ordinary value.
        var member = use.Parent switch
        {
            IPropertyReferenceOperation p => p.Property.ContainingType,
            IInvocationOperation c when c.Instance == use => c.TargetMethod.ContainingType,
            _ => null
        };
        if (member == null || Same(member, field.Field.Type)) switch (use.Parent)
        {
            case INameOfOperation or IForEachLoopOperation or ILockOperation or ISpreadOperation:
            case IIsPatternOperation test when !test.Pattern.DescendantsAndSelf().Any(p =>
                p is IDeclarationPatternOperation or IRecursivePatternOperation { DeclaredSymbol: not null } or IListPatternOperation { DeclaredSymbol: not null }):
                return;
            case IPropertyReferenceOperation { Property.IsIndexer: false }:
                return;
            // Reading a slot is safe. Replacing one can store a borrowed element.
            case IPropertyReferenceOperation or IImplicitIndexerReferenceOperation
                when use.Parent.Parent is not (IAssignmentOperation or ITupleOperation or IIncrementOrDecrementOperation) ||
                    use.Parent.Parent is ISimpleAssignmentOperation { IsRef: false } a && a.Value == use.Parent:
                return;
            // These interfaces expose no way to insert. A cast back to the list is outside this analysis.
            case IConversionOperation { OperatorMethod: null, Type: INamedTypeSymbol { OriginalDefinition.SpecialType:
                    SpecialType.System_Collections_Generic_IEnumerable_T or SpecialType.System_Collections_Generic_IReadOnlyList_T or
                    SpecialType.System_Collections_Generic_IReadOnlyCollection_T } } view when view.Parent is not IConversionOperation:
                if (view.Parent is not IArgumentOperation { Parent: IInvocationOperation { TargetMethod.ContainingType:
                        { Name: "Enumerable", ContainingAssembly.Name: "System.Linq" or "System.Core" } } })
                    facts.Add(At("read-only-use", Name(view.Type!), site));
                return;
            case IInvocationOperation call when call.Instance == use && call.TargetMethod is { ReturnsByRef: false } method:
                if (method.Name is "Add" or "Insert") Insert(field, call, child, facts);
                else if (method.Name is "AddRange" or "InsertRange") facts.Add(At("unknown-child", Name(method), site));
                // No other List method can store an element that was not already in the list.
                else if (method.Name is "AsReadOnly" or "ToArray")
                    facts.Add(At(method.Name == "AsReadOnly" ? "read-only-view" : "shallow-copy", Name(method), site));
                return;
        }
        // Includes extension members, aliases, direct exposure, by-reference uses and constructor reassignments.
        facts.Add(At("unresolved-use", Name(field.Field), site));
    }

    private void Insert(IFieldReferenceOperation field, IInvocationOperation call, ITypeSymbol child, List<Fact> facts)
    {
        var site = field.Syntax.GetLocation();
        var current = field.Instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };
        if (!current && !NewOwner(field))
        {
            facts.Add(At("unresolved-use", Name(field.Field), site));
            return;
        }
        var value = call.Arguments.First(a => a.Parameter?.Ordinal == call.TargetMethod.Parameters.Length - 1).Value;
        obstacle = "unknown-child";
        var origins = Origins(value, child, new(SymbolEqualityComparer.Default));
        if (origins.Length == 0)
        {
            facts.Add(At(obstacle, Name(call.TargetMethod), value.Syntax.GetLocation()));
            return;
        }
        foreach (var origin in origins)
        {
            if (origin.Value is IInvocationOperation factory)
                facts.Add(At("factory", Name(factory.TargetMethod), factory.Syntax.GetLocation()));
            facts.AddRange(origin.Created.Select(c => At("allocation", Name(child), c.Syntax.GetLocation())));
            facts.AddRange(origin.Returned.Select(r => At("returned", Name(child), r.Syntax.GetLocation())));
        }
        facts.Add(At(current ? "insert" : "populate", Name(call.TargetMethod), site));
    }

    private Edge[] Edges() => fields.Select(pair =>
    {
        var child = ((INamedTypeSymbol)((IFieldSymbol)pair.Key).Type).TypeArguments[0];
        var facts = pair.Value;
        var local = types.ContainsKey(child);
        var fresh = local && facts.Any(f => f.Kind is "insert" or "populate") && !facts.Any(f => f.Kind
            is "unknown-list" or "unresolved-use" or "unknown-child" or "caller-supplied" or "reused-child" or "retained-child");
        // A reference alias can bind an external class with the same name as a local candidate.
        return new Edge(Name(pair.Key.ContainingType), pair.Key.Name, local ? Name(child) : Key(child), fresh, [.. facts]);
    }).OrderBy(e => e.Owner, StringComparer.Ordinal).ThenBy(e => e.Field, StringComparer.Ordinal).ToArray();
}
