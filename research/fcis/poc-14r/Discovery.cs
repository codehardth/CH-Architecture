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
    static readonly Dictionary<string, string> PlatformTokens = new()
    {
        ["System.Diagnostics.Contracts"] = "b03f5f7f11d50a3a",
        ["System.Runtime"] = "b03f5f7f11d50a3a",
        ["System.Private.CoreLib"] = "7cec85d7bea7798e",
        ["netstandard"] = "cc7b13ffcd2ddd51",
        ["mscorlib"] = "b77a5c561934e089"
    };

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
        foreach (var compilation in workspace.Sources)
            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var attribute in tree.GetRoot().DescendantNodes().OfType<AttributeSyntax>())
                {
                    if (model.GetSymbolInfo(attribute).Symbol is not IMethodSymbol { ContainingType: { } type }) continue;
                    var (member, target, supported) = Target(model, (AttributeListSyntax)attribute.Parent!);
                    if (Markers.Judge(Name(type), Of(type), Platform(type), supported, [.. markers], candidates) is { } ruling)
                        found.Add(new(compilation.AssemblyName!, member, target, Name(type), Of(type), ruling.Standing.ToString(), ruling.Reason,
                            workspace.At(attribute)));
                }
            }
        return ([.. found], [.. problems]);
    }

    static string Name(INamedTypeSymbol type) => type.ToDisplayString();

    static Identity Of(INamedTypeSymbol type) => new(type.ContainingAssembly.Identity.Name,
        Convert.ToHexStringLower(type.ContainingAssembly.Identity.PublicKeyToken.AsSpan()));

    static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var t = type.BaseType; t != null; t = t.BaseType)
            if (t.ToDisplayString() == "System.Attribute") return true;
        return false;
    }

    // A copy of the attribute in source has the right name and the wrong home.
    static bool Platform(INamedTypeSymbol type) => type.Locations.All(l => l.IsInMetadata) &&
        PlatformTokens.GetValueOrDefault(type.ContainingAssembly.Identity.Name) == Of(type).Token;

    /// <summary>CallIndex uses the same key for a method, with a source position for a local function.</summary>
    public static string Key(IMethodSymbol method)
    {
        var m = (method.ReducedFrom ?? method).OriginalDefinition;
        return m.MethodKind == MethodKind.LocalFunction
            ? Key((IMethodSymbol)m.ContainingSymbol) + "/" + m.Name + "@" + m.Locations.First(l => l.IsInSource).SourceSpan.Start
            : m.ContainingAssembly.Identity.Name + "::" + m.GetDocumentationCommentId();
    }

    static (string Member, string Target, bool Supported) Target(SemanticModel model, AttributeListSyntax list)
    {
        var owner = list.Parent!;
        var specifier = list.Target?.Identifier.ValueText;
        if (specifier is "assembly" or "module") return (model.Compilation.AssemblyName!, specifier, false);
        // A lambda is a value without a name. A verifier has nothing to look up.
        var symbol = owner is AnonymousFunctionExpressionSyntax ? null : owner is BaseFieldDeclarationSyntax field
            ? model.GetDeclaredSymbol(field.Declaration.Variables[0]) : model.GetDeclaredSymbol(owner);
        var id = symbol switch
        {
            IMethodSymbol m => Key(m),
            IPropertySymbol { GetMethod: { } get } => Key(get),
            { } s => model.Compilation.AssemblyName + "::" + (s.GetDocumentationCommentId() ?? s.ContainingSymbol.GetDocumentationCommentId() + "/" + s.Name),
            _ => model.Compilation.AssemblyName + "::" + model.GetEnclosingSymbol(owner.SpanStart)?.GetDocumentationCommentId() + "/lambda"
        };
        // [return: X] and [property: X] describe something other than the declaration they are written on.
        if (specifier is not (null or "method") || specifier == "method" && symbol is not IMethodSymbol) return (id, specifier, false);
        return symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } => (id, "constructor", true),
            IMethodSymbol { MethodKind: MethodKind.PropertyGet } => (id, "getter", true),
            IMethodSymbol { MethodKind: MethodKind.LocalFunction } => (id, "local function", true),
            IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion
                or MethodKind.ExplicitInterfaceImplementation } => (id, "method", true),
            IMethodSymbol => (id, "accessor", false),
            IPropertySymbol { GetMethod: not null } => (id, "property", true),
            INamedTypeSymbol t => (id, t.TypeKind.ToString().ToLowerInvariant(), false),
            null => (id, "lambda", false),
            _ => (id, symbol.Kind.ToString().ToLowerInvariant(), false)
        };
    }
}
