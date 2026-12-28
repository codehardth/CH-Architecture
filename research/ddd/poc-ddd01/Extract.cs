using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Shell adapter. Bind each reference before emitting a fact. Never execute the input project.
static class Extract
{
    static string Key(ITypeSymbol t) => t.ContainingAssembly.Name + "/" + t.ToDisplayString();

    static string Term(INamedTypeSymbol t) =>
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
                    foreach (var parameter in method.Parameters.Where(p => p.Type.Locations.Any(l => l.IsInSource)))
                    {
                        var relation = method.Name switch
                        {
                            "Save" when type.TypeKind == TypeKind.Interface && parameter.Ordinal == 0 => "store",
                            "Publish" when parameter.Ordinal == 0 => "publish",
                            "Handle" when parameter.Ordinal == 0 => "handle",
                            _ => "uses"
                        };
                        yield return At(member.ParameterList.Parameters[parameter.Ordinal], relation, Key(parameter.Type));
                    }
                    foreach (var call in member.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        if (model.GetOperation(call) is not IInvocationOperation op) continue;
                        if (op.TargetMethod.Name is "Save" or "Publish" && op.Arguments.Length == 1 &&
                            op.Arguments[0].Value.Type is { } payload)
                            yield return At(call, op.TargetMethod.Name == "Save" ? "persist" : "publish", Key(payload));
                        if (op is { TargetMethod.Name:"Add", Instance: IFieldReferenceOperation
                                { Field: { IsReadOnly:true, DeclaredAccessibility:Accessibility.Private } field,
                                  Instance:IInstanceReferenceOperation },
                                Arguments: [{ Value:IObjectCreationOperation { Type:{ } child } }] } &&
                            field.Type.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>")
                        {
                            yield return At(call, "owns", Key(child));
                            yield return At(call, "transition", method.Name);
                        }
                    }
                    foreach (var assignment in member.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                        if (model.GetOperation(assignment) is IAssignmentOperation
                            { Target: IMemberReferenceOperation { Instance:IInstanceReferenceOperation } })
                            yield return At(assignment, "transition", method.Name);
                    foreach (var guard in member.DescendantNodes().OfType<IfStatementSyntax>())
                        if (guard.Statement.DescendantNodesAndSelf().OfType<ThrowStatementSyntax>().Any())
                            yield return At(guard, "guard", method.Name);
                }
            }
        }
    }
}
