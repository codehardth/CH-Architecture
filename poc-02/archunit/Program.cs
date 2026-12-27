using ArchUnitNET.Loader;
using System.Reflection;
using System.Text.Json;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

// Each run gets the exact compiled assemblies for one independent fixture.
var policy = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
var assemblies = args.Skip(1).Select(f => Assembly.LoadFrom(Path.GetFullPath(f))).ToArray();
var architecture = new ArchLoader().LoadAssemblies(assemblies).Build();
var counts = new Dictionary<string, int>();
var problems = new List<string>();
foreach (var pair in policy.EnumerateObject())
{
    var source = Types().That().ResideInNamespace(pair.Name);
    counts[pair.Name] = source.GetObjects(architecture).Count();
    foreach (var target in pair.Value.EnumerateArray())
    {
        var blocked = Types().That().ResideInNamespace(target.GetString()!);
        var rule = source.Should().NotDependOnAny(blocked);
        foreach (var violation in rule.Evaluate(architecture).Where(v => !v.Passed))
            problems.Add($"{pair.Name} -> {target.GetString()}: {violation.Description}");
    }
}
Console.WriteLine(JsonSerializer.Serialize(new { counts, problems }));
return counts.Values.Any(n => n == 0) ? 2 : problems.Count > 0 ? 1 : 0;
