using System.Text.Json;
using System.Xml.Linq;
using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

try
{
    if (args.Length != 1) throw new ArgumentException("Expected a directory of source projects");
    Run(Path.GetFullPath(args[0]));
    return 0;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Xml.XmlException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

static void Run(string root)
{
    var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    var projects = Files(root, "*.csproj").ToDictionary(p => p, XDocument.Load);
    if (projects.Count == 0) throw new InvalidDataException("No source projects");
    if (projects.Keys.Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).Count() != projects.Count ||
        projects.Keys.Any(p => projects.Keys.Any(q => p != q &&
            q.StartsWith(Path.GetDirectoryName(p)! + Path.DirectorySeparatorChar, StringComparison.Ordinal))))
        throw new InvalidDataException("Expected distinct project names and disjoint source folders");
    var builds = new Dictionary<string, CSharpCompilation>();
    var stack = new HashSet<string>();
    foreach (var project in projects.Keys) Compile(project);
    var facts = builds.Values.SelectMany(Extract.Read).ToArray();
    if (facts.Length == 0) throw new InvalidDataException("No domain evidence");
    if (facts.Where(f => f.Kind == "term").GroupBy(f => f.Type).Any(g => g.Count() != 1))
        throw new InvalidDataException("Split type declarations need an explicit merge");
    facts = facts.Distinct().OrderBy(f => f.File, StringComparer.Ordinal)
        .ThenBy(f => f.Line).ThenBy(f => f.Kind, StringComparer.Ordinal).ThenBy(f => f.Target, StringComparer.Ordinal).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        schema = "ch.ddd.discovery/1", mode = "review-only",
        contexts = Contexts.Infer(facts), aggregates = Aggregates.Infer(facts)
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));

    IEnumerable<string> Files(string folder, string glob) => Directory.EnumerateFiles(folder, glob, SearchOption.AllDirectories)
        .Where(p => !Path.GetRelativePath(folder, p).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
        .Order(StringComparer.Ordinal);

    CSharpCompilation Compile(string project)
    {
        if (builds.TryGetValue(project, out var existing)) return existing;
        if (!stack.Add(project) || !projects.TryGetValue(project, out var xml))
            throw new InvalidDataException("Cyclic or unavailable project reference");
        var folder = Path.GetDirectoryName(project)!;
        var name = Path.GetFileNameWithoutExtension(project);
        if (xml.Root?.Name != "Project" || string.IsNullOrWhiteSpace(xml.Root.Attribute("Sdk")?.Value) ||
            xml.Descendants().Any(x => x.Name.LocalName is "PackageReference" or "Compile" or "Import" ||
                x.Attribute("Condition") != null || x.Name.Namespace != XNamespace.None ||
                x.Name.LocalName is "EnableDefaultItems" or "EnableDefaultCompileItems" &&
                    !x.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Only simple SDK project graphs supported");
        var references = xml.Descendants("ProjectReference").Select(x =>
        {
            var path = x.Attribute("Include")?.Value;
            if (string.IsNullOrWhiteSpace(path) || x.HasElements || x.Attributes().Count() != 1)
                throw new InvalidDataException("Expected a plain ProjectReference with an Include path");
            return Compile(Path.GetFullPath(path.Replace('\\', '/'), folder)).ToMetadataReference();
        }).ToArray();
        var trees = Files(folder, "*.cs").Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p),
            path: Path.GetRelativePath(root, p).Replace('\\', '/')));
        var compilation = CSharpCompilation.Create(name, trees, [..platform, ..references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0) throw new InvalidDataException(string.Join("\n", errors.Select(e => e.ToString())));
        stack.Remove(project);
        builds.Add(project, compilation);
        return compilation;
    }
}
