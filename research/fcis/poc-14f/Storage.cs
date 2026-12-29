using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

internal static class Storage
{
    // Inspect the actual write target. A value returned by a getter, alias or ref is not proof
    // of storage on the current object. Never infer approval from a marker or a declaring base.
    public static IEnumerable<Write> Read(CSharpCompilation project)
    {
        foreach (var tree in project.SyntaxTrees)
        {
            var model = project.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<ExpressionSyntax>().Where(n =>
                n is AssignmentExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax))
            {
                var target = model.GetOperation(node) switch
                {
                    IAssignmentOperation assignment => assignment.Target,
                    IIncrementOrDecrementOperation update => update.Target,
                    _ => null
                };
                if (target is not IMemberReferenceOperation member ||
                    member.Instance is IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ImplicitReceiver } ||
                    model.GetEnclosingSymbol(node.SpanStart) is not IMethodSymbol method ||
                    method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor ||
                    method.ContainingType is not { TypeKind:TypeKind.Class } owner) continue;
                var declaring = member.Member.ContainingType;
                var inherited = Resolution.Ancestors(owner).Any(t => t.TypeKind == TypeKind.Class &&
                    SymbolEqualityComparer.Default.Equals(t, declaring));
                var storage = Describe(member, method, inherited);
                var location = node.GetLocation().GetLineSpan().StartLinePosition;
                yield return new(Extract.Key(owner), Extract.Key(declaring), member.Member.Name,
                    storage, inherited, tree.FilePath, location.Line + 1, location.Character + 1);
            }
        }
    }

    static string Describe(IMemberReferenceOperation target, IMethodSymbol method, bool inherited)
    {
        var member = target.Member;
        if (member.IsStatic) return "static";
        if (target.Instance is not IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance })
            return "other-receiver";
        if (method.MethodKind != MethodKind.Ordinary || method.IsStatic ||
            target.Syntax.Ancestors().Any(n => n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            return "indirect";
        if (!inherited && !SymbolEqualityComparer.Default.Equals(method.ContainingType, member.ContainingType))
            return "unknown-owner";
        if (member.DeclaringSyntaxReferences.Length != 1) return "opaque";
        if (member is IFieldSymbol { RefKind:RefKind.None, IsReadOnly:false }) return "field";
        if (member is not IPropertySymbol { IsIndexer:false, IsVirtual:false, IsAbstract:false, IsOverride:false,
            RefKind:RefKind.None, SetMethod: { IsInitOnly:false } } p) return "unverified-setter";
        var auto = p.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => f.IsImplicitlyDeclared &&
            SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p));
        if (!auto || !Automatic(p.SetMethod)) return "custom-setter";
        // C# 14 may synthesize a backing field for a property with a custom getter.
        // A read-modify-write invokes that getter even if the setter is automatic.
        if (target.Parent is not ISimpleAssignmentOperation && !Automatic(p.GetMethod))
            return "custom-getter";
        return "auto-property";
    }

    static bool Automatic(IMethodSymbol? accessor) =>
        accessor?.DeclaringSyntaxReferences is [var syntax] &&
        syntax.GetSyntax() is AccessorDeclarationSyntax { Body:null, ExpressionBody:null };
}
