using Documents;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;

// Real driver mappings. Each writer and reader below is one deployed version of an application.
namespace Writers
{
    public sealed class V1 { public int Id { get; set; } public int SchemaVersion { get; set; } = 1;
        public string Customer { get; set; } = "Ann"; public decimal Total { get; set; } = 10m; }
    public sealed class V1Text { public int Id { get; set; } public int SchemaVersion { get; set; } = 1;
        public string Customer { get; set; } = "Ann"; [BsonRepresentation(BsonType.String)] public decimal Total { get; set; } = 10m; }
    public sealed class V2 { public int Id { get; set; } public int SchemaVersion { get; set; } = 2;
        public string Customer { get; set; } = "Ann"; public decimal Total { get; set; } = 42.5m; public string Currency { get; set; } = "THB"; }
    public sealed class V2Note { public int Id { get; set; } public int SchemaVersion { get; set; } = 2;
        public string Customer { get; set; } = "Ann"; public decimal Total { get; set; } = 42.5m; public string Currency { get; set; } = "THB";
        public string? Note { get; set; } }
    public sealed class V2NoteOmitted { public int Id { get; set; } public int SchemaVersion { get; set; } = 2;
        public string Customer { get; set; } = "Ann"; public decimal Total { get; set; } = 42.5m; public string Currency { get; set; } = "THB";
        [BsonIgnoreIfNull] public string? Note { get; set; } }
    public sealed class V2Long { public int Id { get; set; } public int SchemaVersion { get; set; } = 2;
        public string Customer { get; set; } = "Ann"; public decimal Total { get; set; } = 42.5m; public string Currency { get; set; } = "THB";
        public long Quantity { get; set; } = 3; }
}

namespace Readers
{
    public sealed class V1Strict { public int Id { get; set; } [BsonRequired] public int SchemaVersion { get; set; }
        [BsonRequired] public string Customer { get; set; } = ""; [BsonRequired] public decimal Total { get; set; } }
    [BsonIgnoreExtraElements]
    public sealed class V1Ignore { public int Id { get; set; } [BsonRequired] public int SchemaVersion { get; set; }
        [BsonRequired] public string Customer { get; set; } = ""; [BsonRequired] public decimal Total { get; set; } }
    public sealed class V1Keep { public int Id { get; set; } [BsonRequired] public int SchemaVersion { get; set; }
        [BsonRequired] public string Customer { get; set; } = ""; [BsonRequired] public decimal Total { get; set; }
        [BsonExtraElements] public BsonDocument? Extra { get; set; } }
    [BsonIgnoreExtraElements]
    public sealed class V2Required { public int Id { get; set; } [BsonRequired] public int SchemaVersion { get; set; }
        [BsonRequired] public string Customer { get; set; } = ""; [BsonRequired] public decimal Total { get; set; }
        [BsonRequired] public string Currency { get; set; } = ""; }
    [BsonIgnoreExtraElements]
    public sealed class V2Loose { public int Id { get; set; } public int SchemaVersion { get; set; }
        public string? Customer { get; set; } public decimal Total { get; set; } public string? Currency { get; set; } }
    [BsonIgnoreExtraElements]
    public sealed class V2Default { public int Id { get; set; } [BsonRequired] public int SchemaVersion { get; set; }
        [BsonRequired] public string Customer { get; set; } = ""; [BsonRequired] public decimal Total { get; set; }
        [BsonDefaultValue("THB")] public string Currency { get; set; } = "THB"; }
}

public static class Clients
{
    // The driver converts these BSON types into a decimal. Text converts only when it holds a number.
    private static readonly string[] Decimal = ["decimal", "double", "int", "long", "string"];
    private static readonly string[] Integer = ["decimal", "double", "int", "long", "string"];

    private static Expected[] Base(bool enforced) => [
        new("_id", Integer, false, false), new("SchemaVersion", Integer, true, enforced),
        new("Customer", ["string", "null"], true, enforced), new("Total", Decimal, true, enforced)];

    private static Reader Make(string name, Unknown unknown, bool enforced = true, Expected? currency = null) =>
        new(name, currency == null ? Base(enforced) : [.. Base(enforced), currency], unknown, false, []);

    public static readonly Reader V1Strict = Make("orders-1", Unknown.Reject);
    public static readonly Reader V1Ignore = Make("orders-1-ignore", Unknown.Ignore);
    public static readonly Reader V1Keep = Make("orders-1-keep", Unknown.Keep);
    public static readonly Reader V2Required = Make("orders-2", Unknown.Ignore, true, new("Currency", ["string", "null"], true, true));
    public static readonly Reader V2Loose = Make("orders-2-loose", Unknown.Ignore, false, new("Currency", ["string", "null"], true, false));
    public static readonly Reader V2Default = Make("orders-2-default", Unknown.Ignore, true, new("Currency", ["string", "null"], false, false));

    private static readonly (Reader Reader, Type Type)[] Types = [
        (V1Strict, typeof(Readers.V1Strict)), (V1Ignore, typeof(Readers.V1Ignore)), (V1Keep, typeof(Readers.V1Keep)),
        (V2Required, typeof(Readers.V2Required)), (V2Loose, typeof(Readers.V2Loose)), (V2Default, typeof(Readers.V2Default))];

    // The writer's shape comes from what its class really serializes to.
    public static Writer Write(string name, object document) => new(name, ShapeOf(document.ToBsonDocument(document.GetType())));

    public static Shape ShapeOf(BsonDocument document) => new(
        document.TryGetValue("SchemaVersion", out var v) && v.IsInt32 ? v.AsInt32 : null,
        document.Elements.Select(e => new Field(e.Name, Name(e.Value.BsonType))).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray());

    private static string Name(BsonType type) => type switch
    {
        BsonType.Int32 => "int", BsonType.Int64 => "long", BsonType.Decimal128 => "decimal", BsonType.Double => "double",
        BsonType.String => "string", BsonType.Null => "null", BsonType.Boolean => "bool", _ => type.ToString().ToLowerInvariant()
    };

    public static BsonDocument Sample(Shape shape) => new(shape.Fields.Select(f => new BsonElement(f.Name,
        f.Name == "SchemaVersion" && shape.Version is { } v ? v : f.Type switch
        {
            "int" => 3, "long" => 3L, "decimal" => new BsonDecimal128(3m), "double" => 3.5, "string" => "3",
            "null" => BsonNull.Value, "bool" => true, _ => throw new InvalidDataException(f.Type)
        })));

    // Compares the declared reader with the driver on one document.
    public static void Confirm(Shape shape)
    {
        foreach (var (reader, type) in Types)
        {
            string? failure = null;
            try { BsonSerializer.Deserialize(Sample(shape), type); }
            catch (FormatException e) { failure = e.Message; }
            if (failure == null != Agreement.CanRead(reader, shape))
                throw new InvalidOperationException($"{reader.Name} on {string.Join(",", shape.Fields.Select(f => f.Name + ":" + f.Type))}: driver says {failure ?? "ok"}");
        }
    }

    public static int Count => Types.Length;
}
