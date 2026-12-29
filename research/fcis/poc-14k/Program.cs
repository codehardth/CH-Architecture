using System.Text.Json;
using Phase3;

try
{
    if (args.Length is < 1 or > 2) throw new ArgumentException("Expected manifest.json and optional entries.json");
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    var input = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(args[0]), json)!;
    var entries = args.Length == 2 ? JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(args[1]), json)! : [];
    var graph = new Graph(input, entries.Length > 0);
    var coverage = graph.Load();
    var results = entries.Select(e => graph.Analyze(e)).ToArray();
    var complete = input.SolutionRestore == 0 && coverage.Length > 0 &&
        coverage.All(c => c.Evaluated && c.Restore == "ok" && c.Build && c.Errors == 0);
    Console.WriteLine(JsonSerializer.Serialize(new { complete, coverage, paths = graph.Paths(), results }, json));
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
