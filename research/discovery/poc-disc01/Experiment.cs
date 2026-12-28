using Discovery;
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

    public static async Task Run(bool write)
    {
        var realmText = File.ReadAllText(Root + RealmSample.FileName);
        var web = await WebSample.Collect();
        var unnamed = await WebSample.CollectUnnamed();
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
            var input = new Graph(Model.Schema, $"orders-mq06-{i + 1:D2}", Enum.GetValues<Provider>(),
                Enum.GetValues<Provider>().Select(p => new Source(p, Coverage.Complete)).ToArray(),
                [.. web, .. realm, .. Messaging.Collect(sample.Observation, i)]);
            var graph = Wire.Normalize(input);
            var json = Wire.Write(graph);
            var back = Wire.Read<Graph>(json);
            Require(Wire.Write(Wire.Normalize(back)) == json, "stable wire format");
            Require(Wire.Write(Wire.Normalize(input with
            {
                Expected = input.Expected.Reverse().Concat(input.Expected).ToArray(),
                Sources = input.Sources.Reverse().ToArray(),
                Facts = input.Facts.Reverse().Concat(input.Facts).ToArray()
            })) == json, "order and exact duplicate invariance");
            Locations.Verify(back.Facts, realmDoc.RootElement, mqDoc.RootElement, i, code);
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
        var probes = Probes.Run(first!, unnamed, realmText, examples[0],
            facts => Locations.Verify(facts, realmDoc.RootElement, mqDoc.RootElement, 0, code));
        Results.Compare(first!, results.ToArray(), probes, write);
    }
}
