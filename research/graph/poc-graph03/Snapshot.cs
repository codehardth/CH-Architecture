using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace ArchitectureGraph;

internal sealed record Document(string Dataset, string Revision, bool Complete, Node[] Nodes, Edge[] Edges);
internal sealed record Snapshot(string Schema, string Sha256, Document Graph);

internal static class Codec
{
    static string Schema(Document graph) =>
        graph.Nodes.Any(n => n.Kind is Kind.Contract or Kind.ExternalDto or Kind.Term or Kind.Command) ||
        graph.Edges.Any(e => !Model.Legacy(e.From.Kind, e.Relation, e.To.Kind))
            ? "ch.architecture.graph/2" : "ch.architecture.graph/1";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        MaxDepth = 24
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Read<T>(string text) where T : class
    {
        var result = JsonSerializer.Deserialize<T>(text, Options) ?? throw new InvalidDataException("Empty input");
        using var original = JsonDocument.Parse(text);
        if (!JsonElement.DeepEquals(original.RootElement, JsonSerializer.SerializeToElement(result, Options)))
            throw new InvalidDataException("Noncanonical field or enum");
        return result;
    }

    static bool Text(string value) => !string.IsNullOrWhiteSpace(value) && value.Trim() == value &&
        !value.Any(char.IsControl);

    static Document Normalize(Document data)
    {
        if (!Text(data.Dataset) || !Text(data.Revision) || data.Nodes.Length == 0)
            throw new InvalidDataException("Missing inventory or scope");
        var nodes = data.Nodes.ToHashSet();
        foreach (var node in nodes)
            if (node is null || !Text(node.Scope) || !Text(node.Name))
                throw new InvalidDataException("Invalid node");
        foreach (var edge in data.Edges)
        {
            if (edge is null || !nodes.Contains(edge.From) || !nodes.Contains(edge.To))
                throw new InvalidDataException("Dangling edge");
            if (!Model.Valid(edge.From.Kind, edge.Relation, edge.To.Kind))
                throw new InvalidDataException("Invalid relation endpoints");
            var o = edge.Origin;
            if (!Text(o.Source) || !Text(o.Detail) || !Text(o.File) || o.File.Contains(':') ||
                o.File.Contains('\\') || o.File.Split('/').Any(p => p is "" or "." or "..") ||
                !Text(o.Locator) || !Regex.IsMatch(o.Locator, @"^(L[1-9][0-9]*:[1-9][0-9]*|/(?:[^~]|~[01])*)$"))
                throw new InvalidDataException("Invalid origin");
        }
        return data with
        {
            Nodes = nodes.OrderBy(Write, StringComparer.Ordinal).ToArray(),
            Edges = data.Edges.Distinct().OrderBy(Write, StringComparer.Ordinal).ToArray()
        };
    }

    public static Snapshot Pack(Document input)
    {
        var graph = Normalize(input);
        var digest = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(graph, Options));
        return new(Schema(graph), Convert.ToHexStringLower(digest), graph);
    }

    public static Snapshot Join(Snapshot left, Snapshot right)
    {
        var a = left.Graph;
        var b = right.Graph;
        if (a.Dataset != b.Dataset || a.Revision != b.Revision)
            throw new InvalidDataException("Different dataset or revision");
        return Pack(new(a.Dataset, a.Revision, a.Complete && b.Complete,
            [.. a.Nodes, .. b.Nodes], [.. a.Edges, .. b.Edges]));
    }

    public static Snapshot Load(string text)
    {
        var saved = Read<Snapshot>(text);
        var expected = Pack(saved.Graph);
        if (saved.Schema != expected.Schema) throw new InvalidDataException("Unsupported schema");
        if (saved.Sha256 != expected.Sha256 || !saved.Graph.Nodes.SequenceEqual(expected.Graph.Nodes) ||
            !saved.Graph.Edges.SequenceEqual(expected.Graph.Edges))
            throw new InvalidDataException("Snapshot changed or not canonical");
        return expected;
    }
}
