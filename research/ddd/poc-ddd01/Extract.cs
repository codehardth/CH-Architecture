using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Shell adapter. Bind each reference before emitting a fact. Never execute the input project.
static class Extract
{
    internal static string Key(INamedTypeSymbol t) => t.ContainingAssembly.Name + "/" + t.OriginalDefinition.ToDisplayString();

    // A nested function has its own body. Its declarations alone cannot establish
    // that the enclosing method changes state or publishes an event.
    static bool InBody(SyntaxNode node) => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);

    static bool WritesThis(IOperation? target) => target is IMemberReferenceOperation
        { Instance:IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance } };

    internal static string Term(INamedTypeSymbol t) =>
        t.ContainingNamespace.ToDisplayString().Split('.').Reverse()
            .FirstOrDefault(s => s is not ("Domain" or "Application" or "Infrastructure" or "Contracts"))
            is { } part && part != "Shared" && t.ContainingNamespace.ToDisplayString().Contains('.') ? part : "";

    public static IEnumerable<Fact> Read(CSharpCompilation project)
    {
        foreach (var tree in project.SyntaxTrees)
        {
            var model = project.GetSemanticModel(tree);
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var type = model.GetDeclaredSymbol(syntax)!;
                Fact At(SyntaxNode node, string kind, string target) => new(project.AssemblyName!, Key(type),
                    Term(type), kind, target, tree.FilePath, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                yield return At(syntax, "term", type.Name);
                if (!type.IsAbstract)
                    for (var parent = type; parent != null; parent = parent.BaseType)
                        if (parent.GetMembers("Id").OfType<IPropertySymbol>().Any(p => !p.IsStatic && !p.IsIndexer))
                        {
                            yield return At(syntax, "identity", Key(parent));
                            break;
                        }

                foreach (var member in syntax.Members.OfType<MethodDeclarationSyntax>())
                {
                    var method = model.GetDeclaredSymbol(member)!;
                    foreach (var parameter in method.Parameters)
                    {
                        if (parameter.Type is not INamedTypeSymbol parameterType ||
                            !parameterType.Locations.Any(l => l.IsInSource)) continue;
                        var relation = method.Name switch
                        {
                            "Save" when type.TypeKind == TypeKind.Interface && parameter.Ordinal == 0 => "store",
                            "Publish" when parameter.Ordinal == 0 => "publish",
                            "Handle" when parameter.Ordinal == 0 => "handle",
                            _ => "uses"
                        };
                        yield return At(member.ParameterList.Parameters[parameter.Ordinal], relation, Key(parameterType));
                    }
                    foreach (var call in member.DescendantNodes(InBody).OfType<InvocationExpressionSyntax>())
                    {
                        if (model.GetOperation(call) is not IInvocationOperation op) continue;
                        if (op.TargetMethod.Name is "Save" or "Publish" && op.Arguments.FirstOrDefault(a =>
                                a.Parameter?.Ordinal == 0 && !a.IsImplicit)?.Value.Type is INamedTypeSymbol payload &&
                            payload.Locations.Any(l => l.IsInSource))
                            yield return At(call, op.TargetMethod.Name == "Save" ? "persist" : "publish", Key(payload));
                        if (op is { TargetMethod.Name:"Add", Instance: IFieldReferenceOperation
                                { Field: { IsReadOnly:true, DeclaredAccessibility:Accessibility.Private } field,
                                  Instance:IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance } },
                                Arguments: [{ Value:IObjectCreationOperation { Type:INamedTypeSymbol child } }] } &&
                            child.Locations.Any(l => l.IsInSource) &&
                            SymbolEqualityComparer.Default.Equals(field.Type.OriginalDefinition,
                                project.GetTypeByMetadataName("System.Collections.Generic.List`1")) &&
                            !SymbolEqualityComparer.Default.Equals(field.Type.ContainingAssembly, project.Assembly))
                        {
                            yield return At(call, "owns", Key(child));
                            yield return At(call, "transition", method.Name);
                        }
                    }
                    foreach (var node in member.DescendantNodes(InBody).Where(n =>
                        n is AssignmentExpressionSyntax || n.IsKind(SyntaxKind.PreIncrementExpression) ||
                        n.IsKind(SyntaxKind.PreDecrementExpression) || n.IsKind(SyntaxKind.PostIncrementExpression) ||
                        n.IsKind(SyntaxKind.PostDecrementExpression)))
                    {
                        var target = model.GetOperation(node) switch
                        {
                            IAssignmentOperation assignment => assignment.Target,
                            IIncrementOrDecrementOperation update => update.Target,
                            _ => null
                        };
                        if (WritesThis(target)) yield return At(node, "transition", method.Name);
                    }
                    foreach (var guard in member.DescendantNodes(InBody).OfType<IfStatementSyntax>())
                        if (guard.Statement.DescendantNodesAndSelf(InBody).OfType<ThrowStatementSyntax>().Any())
                            yield return At(guard, "guard", method.Name);
                }
            }
        }
    }
}
