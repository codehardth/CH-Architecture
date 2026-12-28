using Endpoints;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

public sealed record Declaration(string Layer, string? Policy, int Line);
public sealed record Location(int Mapping, Declaration[] Rules, int? Anonymous);

// Runtime metadata is flattened. Resolve declaration sites separately, only for the syntax used in
// AppRoutes.cs. Never guess a group from a policy name. An unsupported shape stops the projection.
public sealed class FixtureSource(string text)
{
    public const string Path = "research/discovery/poc-disc02/AppRoutes.cs";
    private readonly SyntaxNode root = CSharpSyntaxTree.ParseText(text).GetRoot();
    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    private static string Literal(ExpressionSyntax expr) => expr is LiteralExpressionSyntax literal
        && literal.IsKind(SyntaxKind.StringLiteralExpression) ? literal.Token.ValueText
        : throw new InvalidDataException("Expected a string literal");
    private static string? Value(AttributeSyntax attr) => attr.ArgumentList is { } args
        ? Literal(args.Arguments.Single().Expression) : null;

    public int Setting(string name) => Line(root.DescendantNodes().OfType<AssignmentExpressionSyntax>()
        .Single(x => x.Left.ToString() == $"options.{name}Policy"));

    public Location Resolve(Observation route)
    {
        var location = route.Controller ? Controller(route) : Minimal(route);
        if (route.Anonymous != location.Anonymous.HasValue ||
            !route.Rules.Select(x => x.Policy).SequenceEqual(location.Rules.Select(x => x.Policy)))
            throw new InvalidDataException($"Source and runtime authorization differ on {route.Key}");
        return location;
    }

    private Location Controller(Observation route)
    {
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m =>
            m.Parent is ClassDeclarationSyntax c && $"Sample.{c.Identifier}.{m.Identifier}" == route.Handler);
        var controller = (ClassDeclarationSyntax)method.Parent!;
        var type = controller.AttributeLists.SelectMany(l => l.Attributes).ToArray();
        var action = method.AttributeLists.SelectMany(l => l.Attributes).ToArray();
        var prefix = Value(type.Single(a => a.Name.ToString() == "Route"));
        var verb = action.Single(a => a.Name.ToString().Equals("Http" + route.Method, StringComparison.OrdinalIgnoreCase));
        var pattern = $"/{prefix}/{Value(verb)}".TrimEnd('/');
        if (pattern != route.Pattern) throw new InvalidDataException($"MVC mapping mismatch on {route.Key}");
        var rules = type.Concat(action).Where(a => a.Name.ToString() == "Authorize")
            .Select(a => new Declaration(type.Contains(a) ? "Controller" : "Action", Value(a), Line(a)));
        var allow = type.Concat(action).SingleOrDefault(a => a.Name.ToString() == "AllowAnonymous");
        return new(Line(method), rules.ToArray(), allow == null ? null : Line(allow));
    }

    private static string Name(InvocationExpressionSyntax call) =>
        ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.ValueText;

    private Location Minimal(Observation route)
    {
        var map = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "Map");
        var call = map.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i =>
            i.ArgumentList.Arguments.Any(a => a.Expression is IdentifierNameSyntax id &&
                $"Sample.AppRoutes.{id.Identifier}" == route.Handler));
        var methods = Name(call) == "MapMethods"
            ? call.ArgumentList.Arguments[1].DescendantNodes().OfType<LiteralExpressionSyntax>().Select(Literal)
            : new[] { Name(call)[3..].ToUpperInvariant() };
        if (!methods.Contains(route.Method)) throw new InvalidDataException($"Method mismatch on {route.Key}");

        var chain = new List<InvocationExpressionSyntax> { call };
        while (true)
        {
            var parent = ((MemberAccessExpressionSyntax)chain[0].Expression).Expression.ToString();
            if (parent == "app") break;
            var group = map.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.ValueText == parent);
            chain.Insert(0, group.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => Name(i) == "MapGroup"));
        }
        if (string.Concat(chain.Select(c => Literal(c.ArgumentList.Arguments[0].Expression))) != route.Pattern)
            throw new InvalidDataException($"Group mapping mismatch on {route.Key}");
        var rules = new List<Declaration>();
        int? anonymous = null;
        foreach (var site in chain)
        {
            foreach (var extension in site.Ancestors().OfType<InvocationExpressionSyntax>())
            {
                if (Name(extension) == "AllowAnonymous") anonymous = Line(extension);
                if (Name(extension) != "RequireAuthorization") continue;
                var arg = extension.ArgumentList.Arguments.SingleOrDefault();
                rules.Add(new(site == call ? "Endpoint" : "Group", arg == null ? null : Literal(arg.Expression), Line(extension)));
            }
        }
        return new(Line(call), rules.ToArray(), anonymous);
    }
}
