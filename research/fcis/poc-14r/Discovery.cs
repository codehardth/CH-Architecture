using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PureContracts;

/// <summary>Member is the id a verifier looks up. A property contract belongs to its getter.</summary>
record Declaration(string Project, string Member, string Target, string Marker, Identity Assembly, string Standing, string Reason, Site Site);

/// <summary>Finds declarations by the bound attribute class. It never compares source text.</summary>
static class Discovery
{
    public static (Declaration[] Declarations, string[] Problems) Find(Workspace workspace, string[] attributes)
    {
        var problems = new List<string>();
        var markers = new List<Marker>();
        foreach (var entry in attributes)
            if (Markers.Parse(entry) is { } marker) markers.Add(marker);
            else problems.Add($"{entry}: malformed");
        // Compare candidates over the whole solution. Two projects can each see a single, different match.
        var candidates = workspace.Sources.SelectMany(c => markers.Select(m => m.Type).Append(Markers.Default).Distinct()
            .SelectMany(name => c.GetTypesByMetadataName(name).Where(t => c.IsSymbolAccessibleWithin(t, c.Assembly)))
            .Select(t => new Candidate(Name(t), Of(t), IsAttribute(t), Platform(t)))).Distinct().ToImmutableArray();
        problems.AddRange(from m in markers let why = Markers.Problem(m, candidates) where why != null
                          select $"{m.Type}{(m.Assembly == null ? "" : ", " + m.Assembly)}: {why}");

        var found = new List<Declaration>();
        problems.AddRange(workspace.Sources.GroupBy(c => c.AssemblyName).Where(g => g.Count() > 1).Select(g => $"{g.Key}: more than one project has this assembly name"));
        foreach (var compilation in workspace.Sources)
        {
            // File-local types can share one id. A verifier could then read the wrong body, marked or not.
            var shared = Methods(compilation).GroupBy(Key).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var attribute in tree.GetRoot().DescendantNodes().OfType<AttributeSyntax>())
                {
                    if (model.GetSymbolInfo(attribute).Symbol is not IMethodSymbol { ContainingType: { } type }) continue;
                    var (member, target, supported) = Target(model, (AttributeListSyntax)attribute.Parent!, attribute);
                    if (Markers.Judge(Name(type), Of(type), Platform(type), supported, [.. markers], candidates) is { } ruling)
                    {
                        if (supported && shared.Contains(member)) problems.Add($"{member}: more than one member has this id");
                        found.Add(new(compilation.AssemblyName!, member, target, Name(type), Of(type), ruling.Standing.ToString(), ruling.Reason,
                            workspace.At(attribute)));
                    }
                }
            }
        }
        return ([.. found], [.. problems]);
    }

    // Outer+Inner and Outer.Inner are different types. ToDisplayString would write both with a dot.
    static string Name(INamedTypeSymbol type) => type.ContainingType is { } outer ? Name(outer) + "+" + type.MetadataName
        : type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName : type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName;

    static Identity Of(INamedTypeSymbol type) => new(type.ContainingAssembly.Identity.Name,
        Convert.ToHexStringLower(type.ContainingAssembly.Identity.PublicKeyToken.AsSpan()), type.ContainingAssembly.Identity.Version.ToString());

    static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var t = type.BaseType; t != null; t = t.BaseType)
            if (t.ToDisplayString() == "System.Attribute") return true;
        return false;
    }

    static bool Platform(INamedTypeSymbol type) =>
        Markers.IsFramework(type.ContainingAssembly.Identity.Name, Of(type).Token, type.Locations.All(l => l.IsInMetadata));

    public static IEnumerable<IMethodSymbol> Methods(CSharpCompilation compilation)
    {
        var pending = new Stack<INamespaceOrTypeSymbol>([compilation.Assembly.GlobalNamespace]);
        while (pending.TryPop(out var container))
            foreach (var member in container.GetMembers())
                if (member is IMethodSymbol method) yield return method;
                else if (member is INamespaceOrTypeSymbol inner) pending.Push(inner);
        foreach (var tree in compilation.SyntaxTrees)
            foreach (var node in tree.GetRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>())
                yield return (IMethodSymbol)compilation.GetSemanticModel(tree).GetDeclaredSymbol(node)!;
    }

    /// <summary>CallIndex uses the same key for a method, with a source position for a local function.</summary>
    public static string Key(IMethodSymbol method)
    {
        var m = (method.ReducedFrom ?? method).OriginalDefinition;
        return m.MethodKind == MethodKind.LocalFunction
            ? Key((IMethodSymbol)m.ContainingSymbol) + "/" + m.Name + "@" + m.Locations.First(l => l.IsInSource).SourceSpan.Start
            : m.ContainingAssembly.Identity.Name + "::" + m.GetDocumentationCommentId();
    }

    static (string Member, string Target, bool Supported) Target(SemanticModel model, AttributeListSyntax list, AttributeSyntax attribute)
    {
        var owner = list.Parent!;
        var specifier = list.Target?.Identifier.ValueText;
        if (specifier is "assembly" or "module") return (model.Compilation.AssemblyName!, specifier, false);
        // A lambda is a value without a name. A verifier has nothing to look up.
        var written = owner is AnonymousFunctionExpressionSyntax ? null : owner is BaseFieldDeclarationSyntax field
            ? model.GetDeclaredSymbol(field.Declaration.Variables[0]) : model.GetDeclaredSymbol(owner);
        // A specifier can move the attribute to a generated member, and the compiler ignores one that does not fit.
        // Ask which symbol really carries this syntax instead of repeating those rules.
        IEnumerable<ISymbol?> places = [written, .. (written as INamedTypeSymbol)?.InstanceConstructors ?? [],
            .. written is IParameterSymbol parameter ? parameter.ContainingType?.GetMembers(parameter.Name).OfType<IPropertySymbol>() ?? [] : []];
        var symbol = places.OfType<ISymbol>().FirstOrDefault(p => p.GetAttributes().Any(a =>
            a.ApplicationSyntaxReference is { } at && at.SyntaxTree == attribute.SyntaxTree && at.Span == attribute.Span));
        if (symbol == null) return (Id(written), owner is AnonymousFunctionExpressionSyntax ? "lambda" : specifier ?? "ignored", false);
        var (target, supported) = symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } => ("constructor", true),
            IMethodSymbol { MethodKind: MethodKind.PropertyGet } => ("getter", true),
            IMethodSymbol { MethodKind: MethodKind.LocalFunction } => ("local function", true),
            IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion
                or MethodKind.ExplicitInterfaceImplementation } => ("method", true),
            IMethodSymbol => ("accessor", false),
            IPropertySymbol { GetMethod: not null } => ("property", true),
            INamedTypeSymbol t => (t.TypeKind.ToString().ToLowerInvariant(), false),
            _ => (symbol.Kind.ToString().ToLowerInvariant(), false)
        };
        return (Id(symbol), target, supported);

        string Id(ISymbol? s) => s switch
        {
            IMethodSymbol m => Key(m),
            IPropertySymbol { GetMethod: { } get } => Key(get),
            not null => model.Compilation.AssemblyName + "::" + (s.GetDocumentationCommentId() ?? s.ContainingSymbol.GetDocumentationCommentId() + "/" + s.Name),
            _ => model.Compilation.AssemblyName + "::" + model.GetEnclosingSymbol(owner.SpanStart)?.GetDocumentationCommentId() + "/lambda"
        };
    }
}
