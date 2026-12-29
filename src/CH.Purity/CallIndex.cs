using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CH.Architecture;

public sealed record Site(string File, int Line, int Column);
public sealed record Link(string From, string To, string Kind, Site Site);
public sealed record Finding(string Owner, string Id, string Detail, Site Site, bool Direct);

public sealed class CallIndex(string[] sources, string[] opaque, string root)
{
    readonly HashSet<string> nodes = new(StringComparer.Ordinal);
    readonly HashSet<Link> calls = [];
    readonly HashSet<Finding> findings = [];
    readonly HashSet<string> initializers = new(StringComparer.Ordinal);
    readonly List<Link> triggers = [];
    readonly HashSet<Finding> resolved = [];

    static string TypeKey(INamedTypeSymbol t) =>
        t.ContainingAssembly.Identity.Name + "::" + t.OriginalDefinition.GetDocumentationCommentId();

    static string Key(IMethodSymbol method)
    {
        var m = (method.ReducedFrom ?? method).OriginalDefinition;
        if (m.MethodKind == MethodKind.LocalFunction)
        {
            var loc = m.Locations.First(l => l.IsInSource);
            return Key((IMethodSymbol)m.ContainingSymbol) + "/" + m.Name + "@" + loc.SourceSpan.Start;
        }
        return m.ContainingAssembly.Identity.Name + "::" +
            (m.GetDocumentationCommentId() ?? throw new InvalidDataException($"No signature for {m}"));
    }

    Site At(Location location)
    {
        var line = location.GetLineSpan();
        var path = Path.GetRelativePath(root, line.Path).Replace('\\','/');
        if (path.StartsWith("../", StringComparison.Ordinal))
            throw new InvalidDataException("Linked source outside scan root: " + path);
        return new Site(path, line.StartLinePosition.Line+1, line.StartLinePosition.Character+1);
    }

    static string Init(INamedTypeSymbol type, bool shared) => TypeKey(type) +
        (shared ? "/static-init" : "/instance-init");

    public void Add(CSharpCompilation compilation, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            var syntax = tree.GetRoot();
            var spans = new List<(SyntaxNode Node, string Owner)>();
            foreach (var node in syntax.DescendantNodes())
            {
                switch (node)
                {
                    case TypeDeclarationSyntax t when model.GetDeclaredSymbol(t) is INamedTypeSymbol type:
                        foreach (var ctor in type.InstanceConstructors)
                        {
                            var key = Key(ctor);
                            if (ctor.IsImplicitlyDeclared || ctor.DeclaringSyntaxReferences.Any(r =>
                                r.GetSyntax() is TypeDeclarationSyntax))
                            {
                                nodes.Add(key);
                                if (type.TypeKind == TypeKind.Class && type.BaseType is { SpecialType: not SpecialType.System_Object } parent)
                                    BaseConstructor(compilation, t, ctor, parent, key, spans);
                            }
                            triggers.Add(new Link(key, Init(type,false), "instance-init", At(t.Identifier.GetLocation())));
                        }
                        // Generated Deconstruct reads every positional property, including discarded values.
                        foreach (var m in type.GetMembers("Deconstruct").OfType<IMethodSymbol>())
                            if (type.IsRecord && m.IsImplicitlyDeclared)
                            {
                                var from = Key(m);
                                nodes.Add(from);
                                var site = At(t.Identifier.GetLocation());
                                foreach (var parameter in m.Parameters)
                                {
                                    IMethodSymbol? getter = null;
                                    for (var record = type; record != null && getter == null; record = record.BaseType)
                                        getter = record.GetMembers(parameter.Name).OfType<IPropertySymbol>().FirstOrDefault()?.GetMethod;
                                    if (getter == null || getter.IsAbstract ||
                                        (getter.IsVirtual || getter.IsOverride) && !getter.IsSealed && !type.IsSealed)
                                        findings.Add(new Finding(from, "FC012U", "Unresolved positional getter: " + parameter.Name, site, false));
                                    else calls.Add(new Link(from, Key(getter), "positional-get", site));
                                }
                            }
                        // Synthesized equality over plain values has nothing to follow. Any other kind stays unresolved.
                        if (type.IsRecord && PureApi.PlainEquality(type))
                            foreach (var m in type.GetMembers().OfType<IMethodSymbol>())
                                if (m.IsImplicitlyDeclared && m.Name is "op_Equality" or "op_Inequality" or "Equals") nodes.Add(Key(m));
                        foreach (var prop in type.GetMembers().OfType<IPropertySymbol>())
                            if (prop.IsImplicitlyDeclared || prop.DeclaringSyntaxReferences.Any(r =>
                                r.GetSyntax() is ParameterSyntax))
                            {
                                if (prop.GetMethod != null) nodes.Add(Key(prop.GetMethod));
                                if (prop.SetMethod != null) nodes.Add(Key(prop.SetMethod));
                            }
                        break;
                    case BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax:
                        if (model.GetDeclaredSymbol(node) is not IMethodSymbol method || method.IsAbstract || method.IsExtern)
                            break;
                        var name = Key(method);
                        if (method.IsStatic && method.MethodKind is MethodKind.Ordinary or
                            MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.UserDefinedOperator
                            or MethodKind.Conversion)
                            triggers.Add(new Link(name, Init(method.ContainingType, true),
                                "type-init", At(node.GetLocation())));
                        if (method.MethodKind == MethodKind.StaticConstructor)
                        {
                            var start = Init(method.ContainingType, true);
                            initializers.Add(start);
                            nodes.Add(start);
                            calls.Add(new Link(start, name, "static-constructor", At(node.GetLocation())));
                        }
                        spans.Add((node, name));
                        break;
                    case ArrowExpressionClauseSyntax arrow when
                        arrow.Parent is PropertyDeclarationSyntax or IndexerDeclarationSyntax:
                        if (model.GetDeclaredSymbol(arrow.Parent) is IPropertySymbol { GetMethod: { } get })
                        {
                            spans.Add((arrow, Key(get)));
                            if (get.IsStatic)
                                triggers.Add(new Link(Key(get), Init(get.ContainingType, true),
                                    "type-init", At(arrow.GetLocation())));
                        }
                        break;
                    case EqualsValueClauseSyntax value when value.Parent is PropertyDeclarationSyntax ||
                        value.Parent?.Parent?.Parent is FieldDeclarationSyntax:
                        var member = model.GetDeclaredSymbol(value.Parent!);
                        if (member?.ContainingType == null || member is IFieldSymbol { IsConst: true }) break;
                        var owner = Init(member.ContainingType, member.IsStatic);
                        initializers.Add(owner);
                        spans.Add((value, owner));
                        break;
                }
            }

            // Attribute each baseline diagnostic to its innermost body, including local functions.
            var direct = new Dictionary<(string, int, int), List<Finding>>();
            foreach (var d in diagnostics.Where(d => d.Location.SourceTree == tree))
            {
                var span = d.Location.SourceSpan;
                var owner = spans.Where(b => b.Node.Span.Contains(span)).OrderBy(b => b.Node.Span.Length).Select(b => b.Owner).FirstOrDefault();
                if (owner == null && syntax.FindNode(span).FirstAncestorOrSelf<TypeDeclarationSyntax>() is {} decl &&
                    model.GetDeclaredSymbol(decl) is INamedTypeSymbol declaringType)
                {
                    owner = TypeKey(declaringType) + "/declaration";
                    nodes.Add(owner);
                }
                owner ??= compilation.AssemblyName + "::<declarations>";
                var issue = new Finding(owner,d.Id,d.GetMessage(CultureInfo.InvariantCulture),At(d.Location),true);
                findings.Add(issue);
                var key = (owner, span.Start, span.Length);
                if (!direct.TryGetValue(key, out var here)) direct[key] = here = [];
                here.Add(issue);
            }

            foreach (var (node, owner) in spans)
            {
                nodes.Add(owner);
                var body = model.GetOperation(node);
                if (body == null && node is ArrowExpressionClauseSyntax arrow)
                    body = model.GetOperation(arrow.Expression);
                if (body == null && node is not AccessorDeclarationSyntax)
                {
                    findings.Add(new Finding(owner,"FC012U","Missing operation body", At(node.GetLocation()),false));
                    continue;
                }
                if (node is ConstructorDeclarationSyntax { Identifier: var name } && model.GetDeclaredSymbol(node) is IMethodSymbol ctor)
                    ImplicitBase(owner, ctor, name.GetLocation(), direct);
                if (body != null) Walk(owner,body,body,direct);
            }
        }
    }

    // Synthesized constructors have no operation body.
    void BaseConstructor(CSharpCompilation compilation, TypeDeclarationSyntax declaration, IMethodSymbol ctor,
        INamedTypeSymbol parent, string key, List<(SyntaxNode Node, string Owner)> spans)
    {
        if (!ctor.IsImplicitlyDeclared)
        {
            if (!ctor.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == declaration.SyntaxTree && r.Span == declaration.Span)) return;
            if (declaration.BaseList?.Types.FirstOrDefault() is PrimaryConstructorBaseTypeSyntax initializer)
            {
                spans.Add((initializer, key)); // includes evaluation of argument expressions
                return;
            }
        }
        if (!ImplicitCalls.ImplicitBase(ctor, out var target)) return;
        var site = At(declaration.Identifier.GetLocation());
        if (target != null && (PureApi.IsFailure(target) || PureApi.IsEmptyBase(target, compilation))) return; // class DomainError : Exception
        if (target == null || !sources.Contains(parent.ContainingAssembly.Identity.Name))
        {
            findings.Add(new Finding(key, "FC012U", "Unresolved base constructor: " + parent, site, false));
            return;
        }
        calls.Add(new Link(key, Key(target), "base", site));
        triggers.Add(new Link(key, Init(parent, true), "type-init", site));
    }

    // An explicit constructor without : base(). CoreAnalyzer judges a base outside the sources at the same place.
    void ImplicitBase(string owner, IMethodSymbol ctor, Location location, Dictionary<(string,int,int), List<Finding>> direct)
    {
        if (!ImplicitCalls.ImplicitBase(ctor, out var target)) return;
        var parent = ctor.ContainingType.BaseType!;
        if (!sources.Contains(parent.ContainingAssembly.Identity.Name)) return;
        var site = At(location);
        if (target == null)
        {
            findings.Add(new Finding(owner, "FC012U", "Unresolved base constructor: " + parent, site, false));
            return;
        }
        calls.Add(new Link(owner, Key(target), "base", site));
        triggers.Add(new Link(owner, Init(parent, true), "type-init", site));
        foreach (var finding in direct.GetValueOrDefault((owner, location.SourceSpan.Start, location.SourceSpan.Length)) ?? [])
            if (finding.Id == "FC012U" && finding.Detail.StartsWith($"Outside analyzed source: {target.ToDisplayString()}.", StringComparison.Ordinal))
                resolved.Add(finding);
    }

    void Walk(string owner, IOperation op, IOperation body,
        Dictionary<(string,int,int), List<Finding>> direct)
    {
        if (op != body && op is ILocalFunctionOperation) return;
        var loc = At(op.Syntax.GetLocation());
        var span = op.Syntax.Span;
        var baseline = direct.GetValueOrDefault((owner,span.Start,span.Length)) ?? [];
        void Unknown(string reason) => findings.Add(new Finding(owner,"FC012U",reason,loc,false));
        void Follow(IMethodSymbol? target, string kind)
        {
            if (target == null || target.MethodKind == MethodKind.BuiltinOperator) return;
            var display = (target.AssociatedSymbol ?? target).ToDisplayString();
            target = target.ReducedFrom ?? target;
            var type = target.ContainingType;
            var assembly = type.ContainingAssembly.Identity.Name;
            if (type.TypeKind is TypeKind.Interface or TypeKind.Delegate || target.IsAbstract ||
                (target.IsVirtual || target.IsOverride) && !target.IsSealed && !type.IsSealed && kind != "sealed-format")
            {
                if (!baseline.Any(f => f.Id == "FC012U")) Unknown("Runtime dispatch: " + target);
                return;
            }
            if (opaque.Contains(assembly))
            {
                if (!baseline.Any(f => f.Id == "FC012U")) Unknown("Metadata only: " + target);
                return;
            }
            if (!sources.Contains(assembly)) return; // External API policy belongs to CoreAnalyzer.
            var key = Key(target);
            calls.Add(new Link(owner,key,kind,loc));
            if (target.MethodKind == MethodKind.Constructor)
                triggers.Add(new Link(owner,Init(type,true),"type-init",loc));
            // An implicit conversion and its operand may share a syntax span.
            foreach (var finding in baseline)
                if (finding.Id == "FC012U" && finding.Detail.StartsWith(
                    $"Outside analyzed source: {display}. Inspect the",StringComparison.Ordinal))
                    resolved.Add(finding);
        }
        foreach (var (method, kind) in ImplicitCalls.Of(op)) Follow(method, kind);
        switch (op)
        {
            case IAnonymousFunctionOperation f when PureApi.IsInline(f): break;
            case IAnonymousFunctionOperation:
                Unknown("Deferred lambda body");
                return;
            case IMethodReferenceOperation x: Follow(x.Method, "method-group"); break;
            case ISpreadOperation x:
                if (!PureApi.Materialized(x.Operand)) Unknown("Deferred enumeration: " + Formatting.Strip(x.Operand).Type);
                break;
            case IInvocationOperation x: Follow(x.TargetMethod, "call"); break;
            case IObjectCreationOperation x: Follow(x.Constructor, "new"); break;
            case IPropertyReferenceOperation { Property.Name: "Key" } x when PureApi.IsGrouping(x.Instance): break;
            case IPropertyReferenceOperation x:
                if (x.Parent is not ISimpleAssignmentOperation a || a.Target != x)
                    Follow(x.Property.GetMethod,"get");
                if (x.Parent is IAssignmentOperation assign && assign.Target == x ||
                    x.Parent is IIncrementOrDecrementOperation)
                    Follow(x.Property.SetMethod,"set");
                break;
            case IFieldReferenceOperation { Field: { IsStatic: true, IsConst: false } field }:
                triggers.Add(new Link(owner, Init(field.ContainingType,true),"type-init",loc));
                break;
            case IBinaryOperation x:
                Follow(x.OperatorMethod, "binary");
                if (x.OperatorMethod is { } opMethod &&
                    x.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr)
                {
                    var name = x.OperatorKind == BinaryOperatorKind.ConditionalAnd ? "op_False" : "op_True";
                    var tests = opMethod.ContainingType.GetMembers(name).OfType<IMethodSymbol>().ToArray();
                    if (tests.Length == 1 && sources.Contains(tests[0].ContainingAssembly.Identity.Name))
                        Follow(tests[0], "short-circuit");
                    else Unknown("Unresolved short-circuit operator: " + name);
                }
                break;
            case IUnaryOperation x: Follow(x.OperatorMethod,"unary"); break;
            case IConversionOperation x: Follow(x.OperatorMethod,"convert"); break;
            case IIncrementOrDecrementOperation x: Follow(x.OperatorMethod,"increment"); break;
            case ICompoundAssignmentOperation x: Follow(x.OperatorMethod,"compound"); break;
            case IForEachLoopOperation loop:
                if (!PureApi.Materialized(loop.Collection)) Unknown("Deferred enumeration: " + Formatting.Strip(loop.Collection).Type);
                break;
        }
        foreach (var child in op.ChildOperations) Walk(owner,child,body,direct);
    }

    public CallGraph Build()
    {
        foreach (var edge in triggers)
            if (initializers.Contains(edge.To) && edge.From != edge.To) calls.Add(edge);
        foreach (var edge in calls.Where(e => !nodes.Contains(e.To)))
            findings.Add(new Finding(edge.From,"FC012U","No source body: "+edge.To,edge.Site,false));
        return new CallGraph(nodes, calls.Where(e => nodes.Contains(e.To)), findings.Except(resolved));
    }
}
