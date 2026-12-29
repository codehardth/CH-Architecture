using System.Text.Json;
using Discovery;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Run the DDD01 and DDD06-07 readers, unchanged, over a manifest captured by POC-14O.
// Usage: Ddd16 manifest.json [--layers A,B] [--policy file] [--model file]
try { return Run(args); }
catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or JsonException or YamlDotNet.Core.YamlException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

static int Run(string[] args)
{
    if (args.Length % 2 == 0) throw new ArgumentException("Expected manifest.json and option pairs");
    var options = new Dictionary<string, string>();
    for (var i = 1; i < args.Length; i += 2)
        if (args[i] is not ("--layers" or "--policy" or "--model") || !options.TryAdd(args[i], args[i + 1]))
            throw new ArgumentException("Unknown or repeated option");
    var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllBytes(args[0]), web) ?? throw new InvalidDataException("Empty manifest");
    var selected = options.TryGetValue("--layers", out var layers) ? layers.Split(',').ToHashSet() : null;
    var unknown = selected?.Except(manifest.Projects.Select(p => p.Layer)).ToArray() ?? [];
    if (unknown.Length > 0) throw new ArgumentException("Unknown layer: " + string.Join(", ", unknown));
    if (options.TryGetValue("--policy", out var policyPath) && !File.Exists(policyPath)) throw new FileNotFoundException("Missing policy");
    var policy = Settings.Read(policyPath ?? "");
    var builds = new Dictionary<string, CSharpCompilation>();
    var coverage = new List<Coverage>();

    foreach (var project in manifest.Projects)
    {
        var closure = new HashSet<string>();
        void Include(string name)
        {
            if (!builds.ContainsKey(name) || !closure.Add(name)) return;
            foreach (var next in manifest.Projects.Single(p => p.Name == name).References) Include(next);
        }
        foreach (var name in project.References) Include(name);
        var binaries = project.Binaries.Length > 0 ? project.Binaries :
            Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll");
        var references = binaries.Distinct().Where(b => !closure.Contains(Path.GetFileNameWithoutExtension(b)))
            .Select(b => (MetadataReference)MetadataReference.CreateFromFile(b))
            .Concat(closure.Select(n => builds[n].ToMetadataReference()));
        var parse = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols:
            project.Defines.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(SyntaxFacts.IsValidIdentifier));
        var trees = project.Files.Select(f =>
        {
            var path = Path.GetRelativePath(manifest.Root, f).Replace('\\', '/');
            return CSharpSyntaxTree.ParseText(File.ReadAllText(f), parse, path);
        }).ToList();
        if (project.Imports.Length > 0)
            trees.Add(CSharpSyntaxTree.ParseText(string.Join("\n", project.Imports.Select(n => $"global using {n};")),
                parse, project.Name + "/obj/Implicit.g.cs"));
        var compilation = CSharpCompilation.Create(project.Name, trees, references, new CSharpCompilationOptions(
            project.Output is "Exe" or "WinExe" ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
            allowUnsafe: true));
        builds.Add(project.Name, compilation);
        var errors = compilation.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
        coverage.Add(new(project.Layer, project.Build, errors, project.Files.Length,
            selected == null || selected.Contains(project.Layer)));
    }

    bool Source(string file) => !file.Contains("/obj/");
    var ordered = manifest.Projects.Where(p => selected == null || selected.Contains(p.Layer))
        .Select(p => builds[p.Name]).ToArray();
    var facts = ordered.SelectMany(Extract.Read).Where(f => Source(f.File)).ToArray();
    // A hand-written partial type has one declaration per file. Keep every fact, but only one identity row.
    facts = facts.Where(f => f.Kind is not ("term" or "identity"))
        .Concat(facts.Where(f => f.Kind is "term" or "identity").GroupBy(f => (f.Kind, f.Type)).Select(g => g.First())).ToArray();
    var collections = new Collections(ordered);
    var all = collections.Read();
    var sites = all.Where(s => Source(s.File)).ToArray();
    var graph = Boundaries.Graph(sites);
    var relations = Boundaries.Relations(graph, sites, facts);
    var changes = sites.Where(s => s.Kind == "added").Select(s =>
        facts.First(f => f.Kind == "term" && f.Type == s.Link.Owner) with
        { Kind = "transition", Target = s.Detail, File = s.File, Line = s.Line });
    facts = facts.Concat(relations).Concat(changes).Distinct().ToArray();
    var markers = policy.Markers.Select(m => Resolution.Resolve(m, ordered)).ToArray();
    var signals = ordered.SelectMany(c => Markers.Read(c, markers)).Distinct().ToArray();
    var concrete = signals.Where(f => f.Kind == "concrete" && Source(f.File)).GroupBy(f => f.Type).Select(g => g.First()).ToArray();
    signals = signals.Where(f => f.Kind != "concrete").Concat(concrete).ToArray();
    var aggregates = Aggregates.Infer(facts);
    var entities = Entities.Rank([..facts, ..signals], aggregates);
    var reviews = Boundaries.Review(entities, graph);
    var reviewed = ReviewedModel.Load(options.GetValueOrDefault("--model"), collections.Links, entities);
    if (reviewed.Mappings.Length > 0) throw new InvalidDataException("Mapping evidence is outside this replay");
    var known = reviews.Select(r => r.Type).ToHashSet();
    var boundaries = Boundaries.Check(sites.Concat(collections.References(reviews).Where(s => Source(s.File)))
        .Where(s => known.Contains(s.Link.Owner) && known.Contains(s.Link.Child)).ToArray(), graph, reviews,
        reviewed.Boundaries, reviewed.ForbiddenReferences);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        coverage, contexts = Contexts.Infer(facts), aggregates, entities, ownership = graph, rootReviews = reviews,
        boundaries, reviewedBy = reviewed.ReviewedBy, generatedSites = all.Length - sites.Length
    }, new JsonSerializerOptions(web) { WriteIndented = true }));
    return coverage.Any(c => c.Scanned && (!c.Build || c.Errors > 0)) ? 2 : 0;
}

record Coverage(string Layer, bool Build, int Errors, int Files, bool Scanned);
record Manifest(string Root, Project[] Projects);
record Project(string Name, string Layer, bool Build, string[] References, string[] Files, string[] Binaries,
    string Defines, string[] Imports, string Output);
