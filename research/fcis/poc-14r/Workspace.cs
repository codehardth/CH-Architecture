using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace PureContracts;

/// <summary>
/// One synthetic project. Projects arrive in dependency order and see each other as metadata, the way
/// MSBuild project references work. Key signs the assembly publicly, which only gives it a token.
/// </summary>
record Project(string Name, string[] Files, string[]? References = null, Dictionary<string, string>? Aliases = null,
    string[]? Defines = null, string? AssemblyName = null, string? Key = null, bool Opaque = false);

sealed class Workspace
{
    static readonly MetadataReference[] Platform = PlatformReferences();
    public string Root { get; }
    public List<(Project Project, CSharpCompilation Compilation)> Projects { get; } = [];
    public IEnumerable<CSharpCompilation> Sources => Projects.Where(p => !p.Project.Opaque).Select(p => p.Compilation);

    public Workspace(string root, IEnumerable<Project> projects)
    {
        Root = Path.GetFullPath(root);
        var images = new Dictionary<string, PortableExecutableReference>();
        foreach (var project in projects)
        {
            var parse = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: project.Defines ?? []);
            var trees = project.Files.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(Root, f)), parse, Path.Combine(Root, f)));
            var references = (project.References ?? []).Select(name =>
            {
                if (!images.TryGetValue(name, out var image)) throw new InvalidDataException($"{project.Name} needs {name} first");
                return project.Aliases?.GetValueOrDefault(name) is { } alias ? image.WithAliases([alias]) : image;
            });
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
            if (project.Key != null)
                options = options.WithPublicSign(true).WithCryptoPublicKey([.. Convert.FromHexString(project.Key)]);
            var compilation = CSharpCompilation.Create(project.AssemblyName ?? project.Name, trees, [.. Platform, .. references], options);
            var stream = new MemoryStream();
            var emitted = compilation.Emit(stream);
            // A marker that does not bind must never look like a missing one.
            if (!emitted.Success) throw new InvalidDataException(project.Name + ": " + string.Join("; ",
                emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
            images.Add(project.Name, MetadataReference.CreateFromImage(stream.ToArray()));
            Projects.Add((project, compilation));
        }
    }

    public Site At(SyntaxNode node) => At(node.GetLocation());

    public Site At(Location location)
    {
        var start = location.GetLineSpan();
        return new(Path.GetRelativePath(Root, start.Path).Replace('\\', '/'), start.StartLinePosition.Line + 1, start.StartLinePosition.Character + 1);
    }

    // The reference pack, not the runtime's implementation assemblies, so symbols match a real build.
    static MetadataReference[] PlatformReferences()
    {
        var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "../../../packs/Microsoft.NETCore.App.Ref"));
        var pack = Directory.GetDirectories(root).Where(d => Path.GetFileName(d).StartsWith("10.", StringComparison.Ordinal))
            .OrderBy(d => Version.Parse(Path.GetFileName(d))).Last();
        return [.. Directory.GetFiles(Path.Combine(pack, "ref/net10.0"), "*.dll").Order(StringComparer.Ordinal).Select(f => MetadataReference.CreateFromFile(f))];
    }
}

record Site(string File, int Line, int Column);
