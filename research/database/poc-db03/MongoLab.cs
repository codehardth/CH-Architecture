using Documents;
using MongoDB.Bson;
using MongoDB.Driver;

public sealed record CaptureResult(string Name, Snapshot Observed, string Outcome);
public sealed record Capture(string Server, int Compared, CaptureResult[] Samples);

public static class MongoLab
{
    // Runs on the server, so names and types leave it but values do not. The version number is the exception.
    private static readonly BsonDocument[] Shapes = [
        BsonDocument.Parse("""{ $project: { _id: 0, version: "$SchemaVersion", fields: { $map: { input: { $objectToArray: "$$ROOT" }, as: "f", in: { Name: "$$f.k", Type: { $type: "$$f.v" } } } } } }"""),
        BsonDocument.Parse("""{ $set: { fields: { $sortArray: { input: "$fields", sortBy: { Name: 1 } } } } }"""),
        BsonDocument.Parse("""{ $group: { _id: { version: "$version", fields: "$fields" }, count: { $sum: 1 } } }""")
    ];

    private static async Task<Snapshot> Discover(IMongoCollection<BsonDocument> orders)
    {
        var info = await (await orders.Database.ListCollectionsAsync(new ListCollectionsOptions { Filter = new BsonDocument("name", orders.CollectionNamespace.CollectionName) })).SingleAsync();
        var groups = await orders.Aggregate<BsonDocument>(Shapes).ToListAsync();
        var stored = groups.Select(g => new Stored(new(
                g["_id"].AsBsonDocument.TryGetValue("version", out var v) ? Clients.Whole(v) : null,
                g["_id"]["fields"].AsBsonArray.Select(f => new Field(f["Name"].AsString, f["Type"].AsString)).ToArray()), g["count"].ToInt64()))
            .OrderBy(s => s.Shape.Version ?? 0).ThenBy(s => s.Shape.ToJson(), StringComparer.Ordinal).ToArray();
        return new(Validators.Read(info["options"].AsBsonDocument), stored, await orders.CountDocumentsAsync(new BsonDocument()));
    }

    // The server judges the same documents as the model.
    private static async Task<int> CompareSchemas(IMongoDatabase db, Trial trial, Snapshot observed)
    {
        var shapes = Probes(trial, observed).ToArray();
        foreach (var shape in shapes) Clients.Confirm(shape);
        if (observed.Validator is not { Schema: { } schema, Unsupported.Length: 0 }) return 0;
        foreach (var shape in shapes)
        {
            var matched = await db.Aggregate<BsonDocument>(new[]
            {
                new BsonDocument("$documents", new BsonArray { Clients.Sample(shape) }),
                new BsonDocument("$match", new BsonDocument("$jsonSchema", BsonDocument.Parse(trial.Validator)))
            }).AnyAsync();
            if (matched != Agreement.Accepts(schema, shape))
                throw new InvalidOperationException($"{trial.Name}: server says {matched} for {shape.ToJson()}");
        }
        return shapes.Length;
    }

    public static IEnumerable<Shape> Probes(Trial trial, Snapshot observed) => trial.Writers.Select(w => w.Shape)
        .Concat(observed.Stored.Select(s => s.Shape)).SelectMany(s => new[] { s }
            .Concat(s.Fields.Where(f => f.Name != "_id").SelectMany(f => new[] { Agreement.Without(s, f.Name) }
                .Concat(new[] { "null", "bool", "string", "int", "long", "double", "decimal", "date", "objectId" }.Select(t => Agreement.With(s, f.Name, t)))))
            .Append(Agreement.Extra(s)));

    public static async Task<Capture> Run()
    {
        var url = new MongoUrl(Environment.GetEnvironmentVariable("DB03_MONGO") ?? "mongodb://unset");
        if (url.Server.Host != "127.0.0.1") throw new ArgumentException("Set DB03_MONGO to a disposable server on 127.0.0.1");
        using var client = new MongoClient(url);
        var name = $"db03_{Guid.NewGuid():N}";
        var db = client.GetDatabase(name);
        try
        {
            var samples = new List<CaptureResult>();
            var probes = 0;
            foreach (var (trial, i) in Cases.All.Select((t, i) => (t, i)))
            {
                var orders = db.GetCollection<BsonDocument>($"orders{i}");
                await db.CreateCollectionAsync(orders.CollectionNamespace.CollectionName);
                await orders.InsertManyAsync(trial.Stored.Select((d, n) =>
                {
                    var value = d as BsonDocument ?? d.ToBsonDocument(d.GetType());
                    value["_id"] = n + 1;
                    return value;
                }));
                if (trial.Validator != null)
                    await db.RunCommandAsync<BsonDocument>(new BsonDocument
                    {
                        ["collMod"] = orders.CollectionNamespace.CollectionName, ["validationLevel"] = trial.Level, ["validationAction"] = trial.Action,
                        ["validator"] = new BsonDocument("$jsonSchema", BsonDocument.Parse(trial.Validator))
                    });
                var observed = await Discover(orders);
                probes += await CompareSchemas(db, trial, observed);
                var outcome = await trial.Consequence(orders);
                Console.WriteLine($"{trial.Name}: {outcome}");
                samples.Add(new(trial.Name, observed, outcome));
            }
            Console.WriteLine($"{probes} documents judged the same by the server and the model");
            var build = await db.RunCommandAsync<BsonDocument>(new BsonDocument("buildInfo", 1));
            return new(build["version"].AsString, probes, samples.ToArray());
        }
        finally { await client.DropDatabaseAsync(name); }
    }
}
