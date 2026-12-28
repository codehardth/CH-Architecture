using Discovery;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

public sealed record Graph(string Schema, string Dataset, Provider[] Expected, Source[] Sources, Fact[] Facts);
public sealed record Report(Quality Quality, Provider[] Expected, int Entities, int Relations, int Observations, Issue[] Issues);

public static class Wire
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 32
    };

    public static string Write<T>(T value) =>
        JsonSerializer.Serialize(value, new JsonSerializerOptions(Options) { WriteIndented = true })
            .ReplaceLineEndings("\n") + "\n";

    public static T Read<T>(string text) where T : class
    {
        // Round-trip the syntax tree to reject non-canonical enum spellings and omitted fields.
        var value = JsonSerializer.Deserialize<T>(text, Options) ?? throw new InvalidDataException("EmptyDocument");
        using var original = JsonDocument.Parse(text);
        if (!JsonElement.DeepEquals(original.RootElement, JsonSerializer.SerializeToElement(value, Options)))
            throw new InvalidDataException("UnexpectedShape");
        return value;
    }

    private static bool Valid(string value) => !string.IsNullOrWhiteSpace(value) &&
        value == value.Trim() && !value.Any(char.IsControl);

    private static void Check(Entity node)
    {
        if (!Valid(node.Name) || !Valid(node.Scope)) throw new InvalidDataException("MissingIdentity");
    }

    public static Graph Normalize(Graph graph)
    {
        if (graph.Schema != Model.Schema) throw new InvalidDataException("UnknownSchema");
        if (!Valid(graph.Dataset) || graph.Sources.Any(x => x == null)) throw new InvalidDataException("MissingScope");
        // The dataset names the providers it should cover. Complete never extends beyond that list.
        if (graph.Expected.Length == 0) throw new InvalidDataException("MissingScope");
        foreach (var fact in graph.Facts)
        {
            if (fact == null) throw new InvalidDataException("MissingFact");
            Check(fact.Subject);
            if (fact.Target != null) Check(fact.Target);
            var (provider, file, locator, _) = fact.Origin;
            if (!Valid(file) || file.Contains('\\') || file.Contains(':') ||
                file.Split('/').Any(segment => segment is "" or "." or "..") || !Valid(locator))
                throw new InvalidDataException("InvalidLocation");
            var code = provider == Provider.AspNetCore;
            var valid = code ? file.EndsWith(".cs", StringComparison.Ordinal) &&
                Regex.IsMatch(locator, "^L[1-9][0-9]{0,8}$")
                : file.EndsWith(".json", StringComparison.Ordinal) && locator.StartsWith('/') &&
                    !Regex.IsMatch(locator, "~(?![01])");
            if (!valid) throw new InvalidDataException("InvalidLocation");
        }
        // Preserve every distinct origin, including disagreements. Only exact duplicates collapse.
        return graph with
        {
            Expected = graph.Expected.Distinct().Order().ToArray(),
            Sources = graph.Sources.OrderBy(s => s.Provider).ThenBy(s => s.Coverage).ToArray(),
            Facts = graph.Facts.Distinct().OrderBy(x => JsonSerializer.Serialize(x, Options), StringComparer.Ordinal).ToArray()
        };
    }

    public static Report Inspect(Graph input)
    {
        var graph = Normalize(input);
        var issues = Assessment.Check(graph.Expected, graph.Sources, graph.Facts);
        var claims = graph.Facts.Select(f => (f.Subject, f.Relation, f.Target)).Distinct().ToArray();
        var entities = claims.Count(x => x.Relation == Relation.Exists);
        return new(Assessment.Level(issues), graph.Expected, entities, claims.Length - entities, graph.Facts.Length, issues);
    }
}

// Small, shell-only builder. Only adapters can supply provenance.
public sealed class Capture
{
    private readonly List<Fact> _facts = [];
    public Fact[] Facts => _facts.ToArray();

    public Entity Node(Kind kind, string scope, string name, Origin at)
    {
        var entity = new Entity(kind, scope, name);
        Add(entity, Relation.Exists, null, at);
        return entity;
    }

    public void Add(Entity from, Relation relation, Entity? to, Origin at) =>
        _facts.Add(new(from, relation, to, at));
}
