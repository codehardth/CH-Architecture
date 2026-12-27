using System.Collections.Immutable;
using System.Text.Json;
using Architecture.Policy;
using Architecture.Specification;

namespace Architecture.Shell;

internal static class EvidenceReader
{
    // The parser accepts invalid UTF-8 and lone surrogates. Reading the text is what fails.
    private static string Decode(Func<string?> read)
    {
        try { return read()!; }
        catch (InvalidOperationException) { throw new FormatException(); }
    }

    private static string Text(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? Decode(element.GetString) : throw new FormatException();

    private static JsonElement.ArrayEnumerator Array(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : throw new FormatException();

    public static ImmutableArray<Check> Checks(JsonElement value)
    {
        var checks = ImmutableArray.CreateBuilder<Check>();
        foreach (var row in Array(value))
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3 ||
                row[2].ValueKind != JsonValueKind.Number || !row[2].TryGetInt32(out var exit))
                throw new FormatException();
            checks.Add(new(Text(row[0]), Text(row[1]), exit));
        }
        return checks.ToImmutable();
    }

    private static void Fields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new FormatException();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in element.EnumerateObject())
        {
            var name = Decode(() => field.Name);
            if (!names.Contains(name) || !seen.Add(name)) throw new FormatException();
        }
    }

    private static Edges? ReadLayer(JsonElement map, string layer)
    {
        if (!map.TryGetProperty(layer, out var values)) return null;
        var edges = Edges.None;
        foreach (var name in Array(values))
        {
            var edge = Text(name) switch
            {
                "Core" => Edges.Core,
                "Infrastructure" => Edges.Infrastructure,
                "Shell" => Edges.Shell,
                _ => throw new FormatException()
            };
            if ((edges & edge) != 0) throw new FormatException();
            edges |= edge;
        }
        return edges;
    }

    private static Graph ReadGraph(JsonElement map)
    {
        Fields(map, "Core", "Infrastructure", "Shell");
        return new(ReadLayer(map, "Core"), ReadLayer(map, "Infrastructure"), ReadLayer(map, "Shell"));
    }

    public static Evidence Report(JsonElement input)
    {
        Fields(input, "projectReferences", "observedUses", "diagnostics");
        var diagnostics = ImmutableArray.CreateBuilder<Finding>();
        foreach (var item in Array(input.GetProperty("diagnostics")))
        {
            Fields(item, "id", "severity");
            diagnostics.Add(new(Text(item.GetProperty("id")), Text(item.GetProperty("severity"))));
        }
        return new(ReadGraph(input.GetProperty("projectReferences")),
            ReadGraph(input.GetProperty("observedUses")), diagnostics.ToImmutable());
    }
}
