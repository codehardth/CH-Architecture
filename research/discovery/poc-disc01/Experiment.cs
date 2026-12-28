using Discovery;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Schema;
using System.Text.Json.Nodes;

public static class Experiment
{
    private const string Root = "../../../";
    public static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException($"Failed {label}");
    }

    public static string Schema()
    {
        var options = new JsonSerializerOptions(Wire.Options);
        options.MakeReadOnly(populateMissingResolver: true);
        var schema = options.GetJsonSchemaAsNode(typeof(Graph),
            new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true }).AsObject();
        schema.Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
        schema["properties"]!["schema"]!["const"] = Model.Schema;
        return Wire.Write(schema);
    }

    private static void VerifyLocations(Graph graph, JsonElement realm, JsonElement messages, string[] code)
    {
        foreach (var origin in graph.Facts.Select(f => f.Origin).Distinct())
        {
            if (origin.Provider == Provider.AspNetCore)
            {
                var line = int.Parse(origin.Locator[1..], CultureInfo.InvariantCulture);
                Require(origin.File == WebSample.FileName && line > 0 && line <= code.Length &&
                    code[line - 1].Contains("Here()", StringComparison.Ordinal), "route source line");
                continue;
            }
            var identity = origin.Provider == Provider.Keycloak;
            Require(origin.File == (identity ? RealmSample.FileName : Messaging.FileName), "observation document");
            var cursor = identity ? realm : messages;
            foreach (var token in origin.Locator[1..].Split('/'))
            {
                var word = token.Replace("~1", "/").Replace("~0", "~");
                cursor = cursor.ValueKind == JsonValueKind.Array
                    ? cursor[int.Parse(word, CultureInfo.InvariantCulture)] : cursor.GetProperty(word);
            }
            Require(cursor.ValueKind is JsonValueKind.String or JsonValueKind.Object, "pointer resolution");
            if (!identity) Require(origin.Locator.Contains("/Observation/", StringComparison.Ordinal), "policy separation");
        }
    }

    public static async Task Run(bool write)
    {
        var realmText = File.ReadAllText(Root + RealmSample.FileName);
        var web = await WebSample.Collect();
        var realm = RealmSample.Read(realmText);
        var raw = File.ReadAllText(Root + Messaging.FileName);
        var examples = JsonSerializer.Deserialize<Example[]>(raw)!;
        Require(examples.Length == 23 && examples.Select(s => s.Name).Distinct().Count() == examples.Length, "MQ06 coverage");
        using var realmDoc = JsonDocument.Parse(realmText);
        using var mqDoc = JsonDocument.Parse(raw);
        var code = File.ReadAllLines(Root + WebSample.FileName);
        var results = new List<Replay>();
        Graph? first = null;
        for (var i = 0; i < examples.Length; i++)
        {
            var sample = examples[i];
            var input = new Graph(Model.Schema, $"orders-mq06-{i + 1:D2}",
                Enum.GetValues<Provider>().Select(p => new Source(p, Coverage.Complete)).ToArray(),
                [.. web, .. realm, .. Messaging.Collect(sample.Observation, i)]);
            var graph = Wire.Normalize(input);
            var json = Wire.Write(graph);
            var back = Wire.Read<Graph>(json);
            Require(Wire.Write(Wire.Normalize(back)) == json, "stable wire format");
            Require(Wire.Write(Wire.Normalize(input with
            {
                Sources = input.Sources.Reverse().ToArray(),
                Facts = input.Facts.Reverse().Concat(input.Facts).ToArray()
            })) == json, "order and exact duplicate invariance");
            VerifyLocations(back, realmDoc.RootElement, mqDoc.RootElement, code);
            Messaging.Verify(sample, back);
            var report = Wire.Inspect(back);
            if (sample.Name == "missing business route")
                Require(report.Quality == Quality.Review && report.Issues is [{ Code: "EmptySource", Provider: Provider.RabbitMq }],
                    "empty binding evidence");
            else Require(report.Quality == Quality.Complete, sample.Name);
            if (sample.Name == "owner not exercised")
                Require(!back.Facts.Any(f => f.Subject.Name == "StockReserved"), "unobserved contract leaked into graph");
            var observed = sample.Observation;
            results.Add(new(sample.Name, observed.Publications.Length, observed.Bindings.Length,
                observed.Receipts.Length, report, sample.Decision.Verdict));
            if (i == 0) first = back;
        }
        Require(results.Sum(r => r.Publications) == 33 && results.Sum(r => r.Bindings) == 36 &&
            results.Sum(r => r.Receipts) == 37, "observation inventory");
        var probes = Probes.Run(first!, realmText, examples[0].Contracts);
        Results.Compare(first!, results.ToArray(), probes, write);
    }
}
