using System.Security.Cryptography;
using System.Text.Json;
using Phase3;

try
{
    if (args.Length is < 1 or > 2) throw new ArgumentException("Expected manifest.json and optional entries.json");
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };
    var bytes = File.ReadAllBytes(args[0]);
    var input = JsonSerializer.Deserialize<Manifest>(bytes, json) ?? throw new InvalidDataException("Empty manifest");
    var manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
    var entries = args.Length == 2 ? JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(args[1]), json)
        ?? throw new InvalidDataException("Empty entry list") : [];
    var graph = new Graph(input, entries.Length > 0);
    var coverage = graph.Load();
    var results = entries.Select(e => graph.Analyze(e)).ToArray();
    var names = coverage.Select(c => c.Name).ToHashSet();
    var complete = input.SolutionRestore == 0 && coverage.Length > 0 &&
        coverage.All(c => c.Evaluated && c.Restore == "ok" && c.Build && c.Errors == 0 &&
            c.Files > 0 && c.References.All(names.Contains));
    Console.WriteLine(JsonSerializer.Serialize(new { manifestSha256, complete, coverage, paths = graph.Paths(), results }, json));
    return complete ? 0 : 2;
}
catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or JsonException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

record Entry(string Method, string Scope);
record Manifest(string Root, int SolutionRestore, Project[] Projects);
record Project(string Name, string Layer, bool Evaluated, string Restore, bool Build, string[] References,
    string[] Files, string[] Binaries, string Defines, string[] Imports, string Output, string[] Codes);
