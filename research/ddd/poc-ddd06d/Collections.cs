using CH.Architecture;
using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

internal sealed partial class Collections(CSharpCompilation[] projects)
{
    readonly Dictionary<IFieldSymbol, Link> fields = new(SymbolEqualityComparer.Default);
    readonly Dictionary<SyntaxTree, SemanticModel> models = projects.SelectMany(p =>
        p.SyntaxTrees.Select(t => p.GetSemanticModel(t))).ToDictionary(m => m.SyntaxTree);
    readonly List<Observation> sites = [];
    public Link[] Links => fields.Values.ToArray();

    public static Observation At(Link link, string kind, string detail, SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return new(link, kind, detail, span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);
    }

    static bool Same(ISymbol? a, ISymbol? b) => SymbolEqualityComparer.Default.Equals(a, b);
    static bool Concrete(INamedTypeSymbol type) => type is
        { TypeKind:TypeKind.Class, IsAbstract:false, IsGenericType:false, IsFileLocal:false }
        && type.Locations.Any(l => l.IsInSource);
    static bool Current(IOperation? op) =>
        op is IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance };

    public Observation[] Read()
    {
        foreach (var (tree, model) in models)
        foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (model.GetDeclaredSymbol(syntax) is not IFieldSymbol
                { DeclaredAccessibility:Accessibility.Private, IsStatic:false, IsReadOnly:true,
                  Type:INamedTypeSymbol { TypeArguments:[INamedTypeSymbol child] } list } field ||
                !Concrete(field.ContainingType) || !Concrete(child) ||
                !list.InstanceConstructors.Any(m => ListOwnership.IsList(m, model.Compilation))) continue;
            var link = new Link(Extract.Key(field.ContainingType), field.Name, Extract.Key(child));
            fields.Add(field, link);
            sites.Add(At(link, "collection", list.Name, syntax));
            if (syntax.Initializer is { } init && model.GetOperation(init.Value) is
                IObjectCreationOperation { Constructor:{ } ctor, Initializer:null } &&
                ListOwnership.IsList(ctor, model.Compilation) && ListOwnership.Fresh(ctor))
                sites.Add(At(link, "allocated", field.Name, init.Value));
        }
        if (fields.Count == 0) return [];
        foreach (var (tree, model) in models)
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is PropertyDeclarationSyntax property &&
                model.GetDeclaredSymbol(property) is IPropertySymbol symbol &&
                Result(symbol) is { } getter && Trace(getter) is { } view &&
                symbol.DeclaredAccessibility != Accessibility.Private)
                sites.Add(At(view.Link, view.Kind, symbol.Name, getter.Syntax));
            if (node is MethodDeclarationSyntax method && model.GetDeclaredSymbol(method) is IMethodSymbol
                { Name:"Save", ContainingType.TypeKind:TypeKind.Interface, IsStatic:false,
                    Parameters:[{ Type:INamedTypeSymbol target }, ..] })
                Store(target, method, "contract");
            if (node is not (InvocationExpressionSyntax or AssignmentExpressionSyntax or
                PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax)) continue;
            var operation = model.GetOperation(node);
            if (operation is IInvocationOperation call)
            {
                if (call.TargetMethod is { Name:"Save", ContainingType.TypeKind:TypeKind.Interface, IsStatic:false,
                    Parameters:[{ Type:INamedTypeSymbol type }, ..] } &&
                    call.Arguments.Any(a => a.Parameter?.Ordinal == 0 && !a.IsImplicit) && !Deferred(node))
                    Store(type, node, "save");
                if (ListOwnership.IsList(call.TargetMethod, model.Compilation) && ListOwnership.Mutates(call.TargetMethod))
                {
                    if (call.TargetMethod.Name is "Add" or "Insert" or "AddRange" or "InsertRange" &&
                        Trace(call.Instance) is { Kind:"live-list" } path && InsideType(path.Link, model, node))
                    {
                        if (call.Instance is IFieldReferenceOperation f && Current(f.Instance) && !Deferred(node))
                            Insertion(path.Link, call, model);
                        else
                            sites.Add(At(path.Link, "unknown-origin", call.TargetMethod.Name, node));
                    }
                    if (ListOwnership.Of(call, model.Compilation) != ListOwnership.Origin.Local)
                        Write(call.Instance, node, call.TargetMethod.Name, model);
                }
                else if (Trace(call.Instance) is { Kind:"child-reference" } && ChangesSelf(call.TargetMethod))
                    Write(call.Instance, node, call.TargetMethod.Name, model);
                continue;
            }
            var write = operation switch
            {
                IAssignmentOperation a => a.Target,
                IIncrementOrDecrementOperation i => i.Target,
                _ => null
            };
            if (write is IFieldReferenceOperation storage && fields.TryGetValue(storage.Field, out var id))
                sites.Add(At(id, "unknown-storage", "reassigned", node));
            if (write is IPropertyReferenceOperation { Property.IsIndexer:true } slot &&
                Trace(slot.Instance) is { Kind:"live-list" } list && InsideType(list.Link, model, node))
                sites.Add(At(list.Link, "unknown-origin", "indexer", node));
            if (write is IMemberReferenceOperation member)
                Write(member.Instance, node, member.Member.Name, model);
            if (write is IArrayElementReferenceOperation index)
                Write(index.ArrayReference, node, "element", model);
        }
        return sites.Distinct().ToArray();
    }

    void Store(INamedTypeSymbol target, SyntaxNode node, string kind)
    {
        var name = Extract.Key(target);
        foreach (var link in fields.Values)
        {
            if (name == link.Owner) sites.Add(At(link, "root-" + kind, name, node));
            if (name == link.Child) sites.Add(At(link, "child-" + kind, name, node));
        }
    }

    static bool Deferred(SyntaxNode n) => n.Ancestors().Any(p =>
        p is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);

    void Insertion(Link link, IInvocationOperation call, SemanticModel model)
    {
        var value = call.Arguments.First(a => a.Parameter?.Ordinal == call.TargetMethod.Parameters.Length - 1).Value;
        if (value is ILocalReferenceOperation local) value = Initializer(local, true);
        var created = Fresh(value, link.Child);
        if (created == null)
        {
            sites.Add(At(link, "unknown-origin", call.TargetMethod.Name, call.Syntax));
            return;
        }
        if (model.GetEnclosingSymbol(call.Syntax.SpanStart) is not IMethodSymbol method) return;
        sites.Add(At(link, "created", link.Child, created.Syntax));
        if (value is IInvocationOperation factory)
            sites.Add(At(link, "factory", factory.TargetMethod.Name, value.Syntax));
        sites.Add(At(link, "added", method.Name, call.Syntax));
    }

    IObjectCreationOperation? Fresh(IOperation? value, string child)
    {
        if (value is IInvocationOperation { TargetMethod: { IsStatic:true, IsAbstract:false, IsVirtual:false } method })
            value = Result(method);
        if (value is IConversionOperation { OperatorMethod:null, IsImplicit:true } convert)
            value = convert.Operand;
        return value is IObjectCreationOperation { Type:INamedTypeSymbol type } creation &&
            Extract.Key(type) == child ? creation : null;
    }

    // Limit factory/getter summaries to one source expression with no branches or dispatch.
    IOperation? Result(ISymbol symbol)
    {
        if (symbol.IsVirtual || symbol.IsOverride || symbol.IsAbstract ||
            symbol.DeclaringSyntaxReferences is not [var reference] ||
            !models.TryGetValue(reference.SyntaxTree, out var model)) return null;
        var expression = reference.GetSyntax() switch
        {
            MethodDeclarationSyntax m => m.ExpressionBody?.Expression ?? Single(m.Body),
            PropertyDeclarationSyntax p => p.ExpressionBody?.Expression ??
                p.AccessorList?.Accessors.Where(a => a.IsKind(SyntaxKind.GetAccessorDeclaration))
                    .Select(a => a.ExpressionBody?.Expression ?? Single(a.Body)).FirstOrDefault(),
            _ => null
        };
        return expression == null ? null : model.GetOperation(expression);

        static ExpressionSyntax? Single(BlockSyntax? block) =>
            block?.Statements is [ReturnStatementSyntax r] ? r.Expression : null;
    }

    static IOperation? Initializer(ILocalReferenceOperation local, bool singleUse)
    {
        if (local.Local.RefKind != RefKind.None) return null;
        IOperation root = local;
        while (root.Parent != null) root = root.Parent;
        var nodes = root.DescendantsAndSelf().ToArray();
        var uses = nodes.OfType<ILocalReferenceOperation>().Where(u => Same(u.Local, local.Local)).ToArray();
        if (singleUse && uses.Length != 1 || uses.Any(u =>
            u.Parent is ITupleOperation or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } ||
            u.Parent is IAssignmentOperation a && a.Target == u || Deferred(u.Syntax))) return null;
        return nodes.OfType<IVariableDeclaratorOperation>().FirstOrDefault(d => Same(d.Symbol, local.Local))
            ?.GetVariableInitializer()?.Value;
    }
}
