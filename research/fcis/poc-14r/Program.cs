using System.Text.Json;
using PureContracts;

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
