using System.Text.Json;
using PureContracts;

// Classifies an identity without an assembly, for the frameworks that this SDK has no reference pack for.
if (args is ["--framework", var name, var token, "metadata" or "source"])
{
    Console.WriteLine(Markers.IsFramework(name, token, args[3] == "metadata") ? "true" : "false");
    return 0;
}
if (args.Length != 1) { Console.Error.WriteLine("Expected cases.json"); return 2; }
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, AllowDuplicateProperties = false,
    UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
};
try
{
    var root = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
    var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(args[0]), json) ?? throw new InvalidDataException("No cases");
    var results = cases.Select(c =>
    {
        var (declarations, problems) = Discovery.Find(new Workspace(root, c.Projects), c.Attributes);
        return new { c.Name, Complete = problems.Length == 0, Problems = problems, Declarations = declarations };
    }).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(results, json));
    return results.All(r => r.Complete) ? 0 : 2;
}
catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

record Case(string Name, string[] Attributes, Project[] Projects);
