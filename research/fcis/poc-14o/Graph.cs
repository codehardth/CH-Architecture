using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Phase3;

record Call(string Caller, string Target, Site Site, bool Traversable);
record Coverage(string Name, string Layer, bool Evaluated, string Restore, string[] Codes, bool Build, int Files,
    int Errors, int Unbound, string[] References, string[] TypeUse, string[] Called, Call[] CrossCalls, Call[] Effects,
    string[] SourceHashes);
record Witness(string Source, string Target, Call[] Steps);

internal sealed partial class Graph(Manifest input, bool traceEntries)
{
    readonly Dictionary<string, CSharpCompilation> builds = [];
    readonly Dictionary<string, PortableExecutableReference> binaries = [];
    readonly Dictionary<string, (IMethodSymbol Symbol, IOperation Body)> methods = [];
    readonly Dictionary<string, List<Call>> outgoing = [];
    readonly List<Call> cross = [];
    readonly HashSet<string> names = input.Projects.Select(p => p.Name).ToHashSet();

    Site At(string name, SyntaxNode node)
    {
        var start = node.GetLocation().GetLineSpan().StartLinePosition;
        return new(name, Path.GetRelativePath(input.Root, node.SyntaxTree.FilePath).Replace('\\', '/'),
            start.Line + 1, start.Character + 1);
    }

    static string Id(IMethodSymbol m) => m.ContainingAssembly.Name + "/" +
        ((m.ReducedFrom ?? m).OriginalDefinition.GetDocumentationCommentId() ?? m.ToDisplayString());

    static string? Effect(ISymbol symbol)
    {
        var type = symbol.ContainingType;
        if (type is null || type.Locations.Any(l => l.IsInSource)) return null;
        return (type.ToDisplayString(), symbol.Name) switch
        {
            ("System.DateTime" or "System.DateTimeOffset", "UtcNow" or "Now" or "Today") => "clock",
            ("System.Guid", "NewGuid" or "CreateVersion7") when symbol is IMethodSymbol => "id",
            ("System.Console", "Write" or "WriteLine" or "ReadLine") => "io",
            ("System.IO.File", _) => "io",
            _ => null
        };
    }

    public Coverage[] Load()
    {
        if (names.Count != input.Projects.Length) throw new InvalidDataException("Duplicate assembly");
        return input.Projects.Select(Compile).ToArray();
    }

    Coverage Compile(Project project)
    {
        var dependencies = new HashSet<string>();
        void Include(string name)
        {
            if (!dependencies.Add(name)) return;
            var target = input.Projects.SingleOrDefault(p => p.Name == name);
            if (target == null) return;
            if (!builds.ContainsKey(name)) throw new InvalidDataException("Expected topological project order");
            foreach (var child in target.References) Include(child);
        }
        foreach (var dep in project.References) Include(dep);
        var references = new List<MetadataReference>();
        var files = project.Binaries.Length > 0 ? project.Binaries :
            Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll");
        foreach (var path in files.Distinct())
        {
            if (dependencies.Contains(Path.GetFileNameWithoutExtension(path))) continue;
            if (!binaries.TryGetValue(path, out var reference))
                binaries.Add(path, reference = MetadataReference.CreateFromFile(path));
            references.Add(reference);
        }
        references.AddRange(dependencies.Where(builds.ContainsKey).Select(n => builds[n].ToMetadataReference()));
        var parse = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols:
            project.Defines.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(SyntaxFacts.IsValidIdentifier));
        // Hash the actual bytes consumed by Roslyn, in manifest order. Keep these hashes in the private report.
        var trees = project.Files.Select(f =>
        {
            using var file = File.OpenRead(f);
            return CSharpSyntaxTree.ParseText(SourceText.From(file, checksumAlgorithm: SourceHashAlgorithm.Sha256), parse, f);
        }).ToList();
        var hashes = trees.Select(t => Convert.ToHexStringLower(t.GetText().GetChecksum().AsSpan())).ToArray();
        if (project.Imports.Length > 0)
            trees.Add(CSharpSyntaxTree.ParseText(string.Join("\n", project.Imports.Select(n => $"global using {n};")),
                parse, Path.Combine(input.Root, "Implicit.g.cs")));
        var options = new CSharpCompilationOptions(project.Output is "Exe" or "WinExe" ?
            OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true);
        var compilation = CSharpCompilation.Create(project.Name, trees, references, options);
        builds.Add(project.Name, compilation);
        var diagnostics = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        var errors = diagnostics.Length;
        Console.Error.WriteLine($"{project.Name}: {trees.Count} syntax trees, {errors} binding errors");
        foreach (var diagnostic in diagnostics.Take(10)) Console.Error.WriteLine(diagnostic);
        var types = new HashSet<string>();
        var calls = new HashSet<string>();
        var remote = new List<Call>();
        var effects = new List<Call>();
        int missing = 0;
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot();
            if (traceEntries)
                foreach (var method in root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
                    if (model.GetDeclaredSymbol(method) is IMethodSymbol symbol && model.GetOperation(method) is { } body)
                        methods[Id(symbol)] = (symbol, body);
            foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                var symbol = model.GetSymbolInfo(name).Symbol;
                if (symbol is INamedTypeSymbol { TypeKind: not TypeKind.Error } type &&
                    type.ContainingAssembly?.Name is { } assembly && assembly != project.Name && names.Contains(assembly))
                    types.Add(assembly);
                if (symbol is IPropertySymbol property && Effect(property) is { } effect &&
                    !name.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => model.GetOperation(i) is INameOfOperation))
                    Record(name.Parent is MemberAccessExpressionSyntax a && a.Name == name ? a : name, null, effect);
            }
            foreach (var node in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var operation = model.GetOperation(node);
                if (operation is INameOfOperation) continue;
                if (operation is not IInvocationOperation op) { missing++; continue; }
                Record(node, op.TargetMethod, Effect(op.TargetMethod));
            }
            void Record(SyntaxNode node, IMethodSymbol? target, string? effect)
            {
                if (effect == null && (target == null || !names.Contains(target.ContainingAssembly.Name))) return;
                var enclosing = model.GetEnclosingSymbol(node.SpanStart);
                var caller = enclosing is IMethodSymbol m ? Id(m) : project.Name + "/initializer";
                // Preserve the same dispatch boundary for downstream projections and local paths.
                var traversable = target is not ({ IsAbstract:true } or { IsVirtual:true } or { IsOverride:true }) &&
                    enclosing is IMethodSymbol { MethodKind: not (MethodKind.AnonymousFunction or MethodKind.LocalFunction) };
                var step = new Call(caller, effect ?? Id(target!), At(effect ?? target!.ToDisplayString(), node), traversable);
                if (effect != null) effects.Add(step);
                if (target != null && target.ContainingAssembly.Name != project.Name && effect == null)
                {
                    calls.Add(target.ContainingAssembly.Name);
                    remote.Add(step);
                    cross.Add(step);
                }
                if (!step.Traversable) return;
                if (!outgoing.TryGetValue(caller, out var edges)) outgoing.Add(caller, edges = []);
                edges.Add(step);
            }
        }
        return new(project.Name, project.Layer, project.Evaluated, project.Restore, project.Codes, project.Build,
            project.Files.Length, errors, missing, project.References, types.Order().ToArray(), calls.Order().ToArray(),
            remote.ToArray(), effects.ToArray(), hashes);
    }

    // Find one shortest witnessed suffix per cross-assembly call. Never dispatch through a virtual slot.
    public IEnumerable<Witness> Paths()
    {
        var suffix = new Dictionary<string, Call[]>();
        foreach (var pair in outgoing)
            if (pair.Value.FirstOrDefault(e => e.Target is "clock" or "id" or "io") is { } end) suffix[pair.Key] = [end];
        for (int depth = 1; depth <= 24; depth++)
        {
            var additions = outgoing.Where(p => !suffix.ContainsKey(p.Key))
                .Select(p => p.Value.FirstOrDefault(e => suffix.ContainsKey(e.Target))).OfType<Call>().ToArray();
            if (additions.Length == 0) break;
            foreach (var edge in additions) suffix[edge.Caller] = [edge, ..suffix[edge.Target]];
        }
        foreach (var start in cross)
            if (outgoing.TryGetValue(start.Caller, out var edges) && edges.Contains(start) &&
                suffix.TryGetValue(start.Target, out var path))
                yield return new(start.Caller, path[^1].Target, [start, ..path]);
    }
}
