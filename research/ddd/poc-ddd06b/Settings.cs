using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

internal sealed record Marker(string Kind, string Type, string? Assembly, int Line);
internal sealed record Settings(Marker[] Markers, string[] Approvals, string? Project)
{
    // Read a research projection, never rewrite the user's policy or activate an exception.
    public static Settings Read(string path)
    {
        if (!File.Exists(path)) return new([], [], null);
        var input = File.ReadAllText(path);
        var parser = new Parser(new StringReader(input));
        while (parser.MoveNext())
            if (parser.Current is AnchorAlias or NodeEvent { Anchor.IsEmpty: false })
                throw new InvalidDataException("Policy aliases are unsupported");
        var yaml = new YamlStream();
        yaml.Load(new StringReader(input));
        if (yaml.Documents.Count != 1) throw new InvalidDataException("Expected one policy document");
        var root = Map(yaml.Documents[0].RootNode);
        var markers = new List<Marker>();
        if (root.TryGetValue("ddd", out var section))
        {
            var ddd = Map(section, "aggregateRoots");
            if (!ddd.TryGetValue("aggregateRoots", out var node))
                throw new InvalidDataException("Expected ddd.aggregateRoots");
            foreach (var (kind, items) in Map(node, "interfaces", "baseClasses"))
                foreach (var item in List(items))
                {
                    string type;
                    string? assembly = null;
                    if (item is YamlScalarNode) type = Text(item);
                    else
                    {
                        var spec = Map(item, "type", "assembly");
                        if (!spec.TryGetValue("type", out var t) || !spec.TryGetValue("assembly", out var a))
                            throw new InvalidDataException("A marker mapping requires type and assembly");
                        type = Text(t);
                        assembly = Text(a);
                        if (!Regex.IsMatch(assembly, @"^[\w.-]+$")) throw new InvalidDataException("Expected a simple assembly name");
                    }
                    if (!Regex.IsMatch(type, @"^[\p{L}_]\w*(\.[\p{L}_]\w*)+(<,*>)?$"))
                        throw new InvalidDataException("Expected a qualified marker, optionally with open generic arity");
                    if (markers.Any(m => m.Kind == kind && m.Type == type && m.Assembly == assembly))
                        throw new InvalidDataException("Duplicate marker");
                    markers.Add(new(kind, type, assembly, checked((int)item.Start.Line)));
                }
        }

        var project = root.TryGetValue("project", out var file) ? Text(file) : null;
        if (!root.TryGetValue("purity", out var purity)) return new(markers.ToArray(), [], project);
        var policy = Map(purity, "profile", "entities");
        if (!policy.TryGetValue("profile", out var mode)) throw new InvalidDataException("Missing purity profile");
        if (Text(mode) == "strict" && policy.Count == 1) return new(markers.ToArray(), [], project);
        if (Text(mode) != "pragmatic" || !policy.TryGetValue("entities", out var entities))
            throw new InvalidDataException("Expected strict or pragmatic with explicit entities");
        var names = List(entities).Select(Text).ToArray();
        if (names.Length == 0 || names.Distinct().Count() != names.Length ||
            names.Any(n => !Regex.IsMatch(n, @"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)+$")))
            throw new InvalidDataException("Expected distinct qualified entity names");
        return new(markers.ToArray(), names, project);
    }

    static Dictionary<string, YamlNode> Map(YamlNode node, params string[] allowed)
    {
        if (node is not YamlMappingNode map) throw new InvalidDataException("Expected mapping");
        var result = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var (key, value) in map.Children)
        {
            var name = Text(key);
            if ((allowed.Length > 0 && !allowed.Contains(name)) || !result.TryAdd(name, value))
                throw new InvalidDataException("Unknown or duplicate setting " + name);
        }
        return result;
    }

    static IEnumerable<YamlNode> List(YamlNode node) => node is YamlSequenceNode list ?
        list.Children : throw new InvalidDataException("Expected list");

    static string Text(YamlNode node) => node is YamlScalarNode { Value: { Length: > 0 } value } &&
        value == value.Trim() ? value : throw new InvalidDataException("Expected nonempty scalar");
}
