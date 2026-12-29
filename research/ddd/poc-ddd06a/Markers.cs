using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class Markers
{
    public static IEnumerable<Fact> Read(CSharpCompilation project, Resolution[] rules)
    {
        foreach (var tree in project.SyntaxTrees)
        {
            var model = project.GetSemanticModel(tree);
            foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(syntax) is not { TypeKind:TypeKind.Class, IsAbstract:false } type) continue;
                var line = syntax.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                Fact At(string kind, string value) => new(project.Assembly.Name, Extract.Key(type), Extract.Term(type),
                    kind, value, tree.FilePath, line);
                yield return At("concrete", type.Name);
                foreach (var ancestor in Resolution.Ancestors(type))
                {
                    var key = Extract.Key(ancestor);
                    var contract = ancestor.TypeKind == TypeKind.Interface;
                    var origin = ancestor.OriginalDefinition.Locations.FirstOrDefault(l => l.IsInSource)?.GetLineSpan();
                    Fact MarkerAt(string kind) => origin is { } site
                        ? new(project.Assembly.Name, Extract.Key(type), Extract.Term(type), kind, key,
                            site.Path, site.StartLinePosition.Line + 1)
                        : At(kind, key);
                    if (contract && ancestor is { Name:"IAggregateRoot", Arity:0 } ||
                        !contract && ancestor is { Name:"AggregateRoot", Arity:0 or 1 })
                        yield return MarkerAt("convention");
                    if (rules.Any(r => r.IsMatch(ancestor)))
                        yield return MarkerAt("declared");
                    if (contract && ancestor.Name == "IEntity" ||
                        !contract && ancestor.Name is "BaseEntity" or "Entity" or "AuditableEntity")
                        yield return MarkerAt("entity-marker");
                    if (ancestor.Name is "ValueObject" or "IValueObject") yield return MarkerAt("value-marker");
                }
                var mappedMembers = type.GetMembers().Where(m => !m.IsStatic &&
                    m is IFieldSymbol or IPropertySymbol { IsIndexer:false });
                foreach (var attribute in type.GetAttributes().Concat(mappedMembers.SelectMany(m => m.GetAttributes())))
                {
                    if (attribute.AttributeClass is not { } a ||
                        a.ContainingAssembly.Name != "System.ComponentModel.Annotations") continue;
                    if (a.ToDisplayString() is "System.ComponentModel.DataAnnotations.KeyAttribute" or
                        "System.ComponentModel.DataAnnotations.Schema.TableAttribute")
                        yield return At("mapping", a.ToDisplayString());
                    if (a.ToDisplayString() == "System.ComponentModel.DataAnnotations.Schema.ComplexTypeAttribute")
                        yield return At("value-marker", a.ToDisplayString());
                }
            }
        }
    }
}
