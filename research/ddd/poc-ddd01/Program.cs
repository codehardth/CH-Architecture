using System.Text.Json;
using System.Xml.Linq;
using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

try
{
    if (args.Length != 1 && args is not [_, "--policy", _])
        throw new ArgumentException("Expected a source directory and optionally --policy <file>");
    var root = Path.GetFullPath(args[0]);
    if (args.Length == 3 && !File.Exists(args[2])) throw new InvalidDataException("Policy file not found");
    Run(root, Settings.Read(args.Length == 3 ? args[2] : Path.Combine(root, "architecture.yaml")));
    return 0;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Xml.XmlException or YamlDotNet.Core.YamlException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

static void Run(string root, Settings policy)
{
    // The host's dependency list also includes Discovery, Roslyn and YamlDotNet.
    // Only the shared runtime belongs to a package-free input compilation.
    var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
    var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Where(path => Path.GetDirectoryName(path) == runtime)
        .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    var projects = Files(root, "*.csproj").ToDictionary(p => p, XDocument.Load);
    if (projects.Count == 0) throw new InvalidDataException("No source projects");
    var names = projects.ToDictionary(p => p.Key, p =>
        p.Value.Descendants("AssemblyName").LastOrDefault()?.Value.Trim() ?? Path.GetFileNameWithoutExtension(p.Key));
    if (names.Values.Any(n => string.IsNullOrWhiteSpace(n) || n.Contains('$') || n.Contains('/')) ||
        names.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != projects.Count ||
        projects.Keys.Any(p => projects.Keys.Any(q => p != q &&
            q.StartsWith(Path.GetDirectoryName(p)! + Path.DirectorySeparatorChar, StringComparison.Ordinal))))
        throw new InvalidDataException("Expected distinct literal assembly names and disjoint source folders");
    var builds = new Dictionary<string, CSharpCompilation>();
    var stack = new HashSet<string>();
    foreach (var project in projects.Keys) Compile(project);
    var facts = builds.Values.SelectMany(Extract.Read).ToArray();
    if (facts.Length == 0) throw new InvalidDataException("No domain evidence");
    if (facts.Where(f => f.Kind == "term").GroupBy(f => f.Type).Any(g => g.Count() != 1))
        throw new InvalidDataException("Split type declarations need an explicit merge");
    facts = facts.Distinct().OrderBy(f => f.File, StringComparer.Ordinal)
        .ThenBy(f => f.Line).ThenBy(f => f.Kind, StringComparer.Ordinal).ThenBy(f => f.Target, StringComparer.Ordinal).ToArray();
    var ordered = builds.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value).ToArray();
    var markers = policy.Markers.Select(m => Resolution.Resolve(m, ordered)).ToArray();
    var signals = ordered.SelectMany(c => Markers.Read(c, markers)).Distinct().ToArray();
    var aggregates = Aggregates.Infer(facts);
    var entities = Entities.Rank([..facts, ..signals], aggregates);
    var approvals = new List<string>();
    var unresolved = new List<string>();
    foreach (var name in policy.Approvals)
    {
        var matches = builds.Where(p => policy.Project == null ||
                Path.GetRelativePath(root, p.Key).Replace('\\', '/') == policy.Project)
            .Select(p => p.Value.Assembly.GetTypeByMetadataName(name))
            .OfType<INamedTypeSymbol>().Where(t => t is { TypeKind:TypeKind.Class, IsAbstract:false,
                IsGenericType:false, IsFileLocal:false, ContainingType:null }).ToArray();
        if (matches.Length == 1) approvals.Add(Extract.Key(matches[0]));
        else unresolved.Add(name);
    }
    var writes = ordered.SelectMany(Storage.Read).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        schema = "ch.ddd.discovery/1", mode = "review-only",
        contexts = Contexts.Infer(facts), aggregates, markers, entities,
        approvedTypes = approvals, unresolvedApprovals = unresolved,
        mutations = Preview.Compare(writes, approvals.ToArray())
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
        var name = names[project];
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
            return Compile(Path.GetFullPath(path.Replace('\\', '/'), folder));
        }).Distinct().ToArray();
        IEnumerable<Compilation> dependencies = references;
        if (xml.Descendants("DisableTransitiveProjectReferences").LastOrDefault()?.Value.Trim()
                .Equals("true", StringComparison.OrdinalIgnoreCase) != true)
            dependencies = dependencies.Concat(references.SelectMany(c =>
                c.References.OfType<CompilationReference>().Select(r => r.Compilation)));
        var metadata = dependencies.Distinct().Select(c => c.ToMetadataReference());
        var trees = Files(folder, "*.cs").Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p),
            path: Path.GetRelativePath(root, p).Replace('\\', '/')));
        // Support the standard Microsoft.NET.Sdk C# class library global usings.
        if (xml.Descendants("ImplicitUsings").LastOrDefault()?.Value.Trim().ToLowerInvariant() is "true" or "enable")
            trees = trees.Append(CSharpSyntaxTree.ParseText(
                "global using System; global using System.Collections.Generic; global using System.IO; " +
                "global using System.Linq; global using System.Net.Http; global using System.Threading; " +
                "global using System.Threading.Tasks;", path: "Sdk.GlobalUsings.g.cs"));
        var compilation = CSharpCompilation.Create(name, trees, [..platform, ..metadata],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0) throw new InvalidDataException(string.Join("\n", errors.Select(e => e.ToString())));
        stack.Remove(project);
        builds.Add(project, compilation);
        return compilation;
    }
}
