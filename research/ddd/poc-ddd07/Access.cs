using CH.Architecture;
using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

internal sealed partial class Collections
{
    sealed record Access(Link Link, string Kind, bool ThroughOwner, bool Unstable = false);

    Access? Trace(IOperation? value, int depth = 0)
    {
        if (depth > 20) return null;
        Access? Follow(IOperation? origin) => Trace(origin, depth + 1);
        switch (value)
        {
            case IConversionOperation { OperatorMethod:null } cast when cast.Conversion.IsIdentity || cast.Conversion.IsReference:
                return Follow(cast.Operand);
            case IConditionalAccessOperation access:
                return Follow(access.WhenNotNull);
            case IConditionalAccessInstanceOperation instance:
                var parent = instance.Parent;
                while (parent != null && parent is not IConditionalAccessOperation) parent = parent.Parent;
                return parent is IConditionalAccessOperation conditional ? Follow(conditional.Operation) : null;
            case ILocalReferenceOperation local:
                var origin = Follow(Initializer(local, false, out var unstable));
                return unstable && origin != null ? origin with { Unstable = true } : origin;
            case IFieldReferenceOperation field when fields.TryGetValue(field.Field, out var link):
                return new(link, "live-list", Current(field.Instance));
            case IPropertyReferenceOperation { Property.IsIndexer:true } index:
                return Element(Follow(index.Instance));
            case IArrayElementReferenceOperation index:
                return Element(Follow(index.ArrayReference));
            case IPropertyReferenceOperation property when Follow(Result(property.Property)) is { } getter:
                return getter with { ThroughOwner = getter.ThroughOwner && Current(property.Instance) };
            case IInvocationOperation call when call.Instance != null &&
                models.TryGetValue(call.Syntax.SyntaxTree, out var model) &&
                ListOwnership.IsList(call.TargetMethod, model.Compilation) &&
                Follow(call.Instance) is { Kind:"live-list" } list:
                return call.TargetMethod.Name switch
                {
                    "AsReadOnly" => list with { Kind = "read-only-view" },
                    "ToArray" => list with { Kind = "snapshot" },
                    _ => null
                };
            case IInvocationOperation method when method.Instance != null &&
                Follow(Result(method.TargetMethod)) is { } result:
                return result with { ThroughOwner = result.ThroughOwner && Current(method.Instance) };
            default: return null;
        }

        // Copying a container never detaches a mutable element.
        static Access? Element(Access? a) => a is { Kind:"live-list" or "read-only-view" or "snapshot" }
            ? a with { Kind = "child-reference" } : null;
    }

    static bool InsideType(Link link, SemanticModel model, SyntaxNode node) =>
        model.GetEnclosingSymbol(node.SpanStart)?.ContainingType is { } owner && Extract.Key(owner) == link.Owner;

    void Write(IOperation? receiver, SyntaxNode node, string detail, SemanticModel model)
    {
        if (Trace(receiver) is not { } path) return;
        var inside = path.ThroughOwner && !Deferred(node) &&
            model.GetEnclosingSymbol(node.SpanStart) is IMethodSymbol { IsStatic:false } method &&
            Extract.Key(method.ContainingType) == path.Link.Owner;
        var kind = path.Unstable ? "indirect-write" :
            path.Kind == "snapshot" ? "snapshot-write" : inside ? "root-write" :
            InsideType(path.Link, model, node) ? "indirect-write" :
            path.Kind == "child-reference" ? "child-write" : "list-write";
        sites.Add(At(path.Link, kind, detail, node));
    }

    bool ChangesSelf(IMethodSymbol method)
    {
        if (method.IsStatic || method.IsVirtual || method.IsOverride ||
            method.DeclaringSyntaxReferences is not [var reference] ||
            !models.TryGetValue(reference.SyntaxTree, out var model)) return false;
        return reference.GetSyntax().DescendantNodes().OfType<ExpressionSyntax>()
            .Where(n => !Deferred(n) && n is AssignmentExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax)
            .SelectMany(n => Targets(model.GetOperation(n)))
            .OfType<IMemberReferenceOperation>().Any(m => Current(m.Instance));
    }

    public IEnumerable<Observation> References(RootReview[] reviews)
    {
        var roots = reviews.Where(r => r.Status != "Uncertain").Select(r => r.Type).ToHashSet();
        foreach (var (tree, model) in models)
        foreach (var node in tree.GetRoot().DescendantNodes().Where(n =>
            n is PropertyDeclarationSyntax or VariableDeclaratorSyntax))
        {
            var symbol = model.GetDeclaredSymbol(node);
            var type = symbol switch
            {
                IPropertySymbol { IsStatic:false } property => property.Type,
                IFieldSymbol { IsStatic:false } field => field.Type,
                _ => null
            };
            if (type is not INamedTypeSymbol target || symbol?.ContainingType == null || !Concrete(target)) continue;
            var from = Extract.Key(symbol.ContainingType);
            var to = Extract.Key(target);
            if (from != to && roots.Contains(from) && roots.Contains(to))
                yield return At(new(from, symbol.Name, to), "reference", symbol.Name, node);
        }
    }
}
