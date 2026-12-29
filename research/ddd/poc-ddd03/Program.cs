using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Shop.Sales.Adapters;

if (args is ["translate", var status, var code])
{
    Console.WriteLine(JsonSerializer.Serialize(Translator.Convert(new((Vendor.Status)int.Parse(status), code)).ToString()));
    return;
}
if (args is not (["scan", _] or ["scan", _, "--all-namespaces"]))
    throw new ArgumentException("scan ROOT [--all-namespaces] | translate STATUS CODE");
var directory = args[1];
// The context survey reads references from layer namespaces only. GRAPH04 needs every project.
var everywhere = args.Length == 3;
var root = Path.GetFullPath(directory);
var paths = Directory.EnumerateFiles(root, "*.cs", new EnumerationOptions
    { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint })
    .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
    .Where(f => !f.Split('/').Any(s => s is "bin" or "obj" or ".git" or "Tests" or "Testing"
        || s.EndsWith(".Tests") || s.EndsWith(".Testing")))
    .Where(f => !f.EndsWith(".g.cs") && !f.EndsWith(".Designer.cs") && !f.EndsWith("ModelSnapshot.cs"))
    .Order(StringComparer.Ordinal).ToArray();
var trees = paths.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, f)), path: f)).ToArray();
// A deliberately approximate source universe. No project evaluation, restore or external code execution.
var refs = new[] { typeof(object).Assembly.Location, typeof(Enumerable).Assembly.Location };
var compilation = CSharpCompilation.Create("Survey", trees, refs.Select(f => MetadataReference.CreateFromFile(f)));
var types = new List<object>();
var links = new List<object>();
int unresolved = 0, skipped = 0, syntaxErrors = 0;
foreach (var tree in trees)
{
    var model = compilation.GetSemanticModel(tree);
    syntaxErrors += tree.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
    foreach (var decl in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
    {
        if (model.GetDeclaredSymbol(decl) is not INamedTypeSymbol symbol || Excluded(symbol))
        {
            skipped++;
            continue;
        }
        var name = Key(symbol);
        var ns = symbol.ContainingNamespace.ToDisplayString();
        types.Add(new { name, ns, file = tree.FilePath, line = Line(decl.Identifier.GetLocation()) });
        if (!everywhere && !ns.Split('.').Any(p => p is "Domain" or "Application" or "Contracts" or "Adapters")) continue;
        // Only the declaring type owns a signature. Do not charge nested members to the outer type.
        foreach (var item in decl.DescendantNodes(n => n == decl || n is not BaseTypeDeclarationSyntax))
        {
            var position = item switch
            {
                ParameterSyntax p => p.Type,
                PropertyDeclarationSyntax p => p.Type,
                FieldDeclarationSyntax f => f.Declaration.Type,
                MethodDeclarationSyntax m => m.ReturnType,
                BaseTypeSyntax b => b.Type,
                _ => null
            };
            if (position is not null)
            {
                foreach (var type in Flatten(model.GetTypeInfo(position).Type))
                {
                    if (type is null || Excluded(type)) { unresolved++; continue; }
                    if (type.Locations.Any(l => l.IsInSource)) Add(type, "signature", position, position.Parent is MethodDeclarationSyntax ? "return" :
                        position.Parent is ParameterSyntax ? "parameter" : "declaration");
                }
            }
            if (item is InvocationExpressionSyntax invocation)
            {
                if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol callee ||
                    callee.ContainingType is null || Excluded(callee.ContainingType)) { unresolved++; continue; }
                if (callee.Locations.Any(l => l.IsInSource))
                    Add(callee.ContainingType, "call", invocation, callee.OriginalDefinition.GetDocumentationCommentId());
            }
            if (item is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax &&
                model.GetSymbolInfo(item).Symbol is IPropertySymbol property &&
                property.Locations.Any(l => l.IsInSource) && !Excluded(property.ContainingType))
                Add(property.ContainingType, "member", item, property.Name);
        }

        void Add(INamedTypeSymbol target, string kind, SyntaxNode syntax, string? member = null)
        {
            var method = syntax.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            var caller = method == null ? null : model.GetDeclaredSymbol(method)?.GetDocumentationCommentId();
            links.Add(new { from = name, to = Key(target), kind, caller, member,
                file = tree.FilePath, line = Line(syntax.GetLocation()),
                column = syntax.GetLocation().GetLineSpan().StartLinePosition.Character + 1 });
        }
    }
}
Console.WriteLine(JsonSerializer.Serialize(new { files = paths.Length, syntaxErrors, skipped, unresolved, types, links }));

static string Key(INamedTypeSymbol t) => t.OriginalDefinition.ToDisplayString();
static int Line(Location l) => l.GetLineSpan().StartLinePosition.Line + 1;
static bool Ambiguous(INamedTypeSymbol t) => t.DeclaringSyntaxReferences.Length > 1 &&
    t.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is not TypeDeclarationSyntax d ||
        !d.Modifiers.Any(SyntaxKind.PartialKeyword));

static bool Excluded(INamedTypeSymbol type)
{
    // A nested type inherits the identity limitations of each enclosing declaration.
    for (var current = type; current is not null; current = current.ContainingType)
        if (current.TypeKind == TypeKind.Error || current.IsFileLocal || Ambiguous(current)) return true;
    return false;
}

static IEnumerable<INamedTypeSymbol?> Flatten(ITypeSymbol? type)
{
    while (type is IArrayTypeSymbol array) type = array.ElementType;
    if (type is INamedTypeSymbol named)
    {
        yield return named;
        // In Envelope<T>.Result, Roslyn stores T on Envelope, not on Result.
        for (var current = named; current is not null; current = current.ContainingType)
            foreach (var argument in current.TypeArguments.SelectMany(Flatten))
                yield return argument;
    }
    else if (type is null) yield return null;
}
