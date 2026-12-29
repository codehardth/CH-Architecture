using Documents;
using MongoDB.Bson;

public static class Validators
{
    private const string Head = """ "_id": { "bsonType": "int" }, "Customer": { "bsonType": "string" }, "Total": { "bsonType": "decimal" } """;
    public const string V1 = $$"""{ "additionalProperties": false, "required": ["_id", "SchemaVersion", "Customer", "Total"], "properties": { "SchemaVersion": { "enum": [1] }, {{Head}} } }""";
    public const string V2 = $$"""{ "additionalProperties": false, "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "SchemaVersion": { "enum": [2] }, {{Head}}, "Currency": { "bsonType": "string" }, "Note": { "bsonType": "string" }, "Quantity": { "bsonType": "int" } } }""";
    public const string Both = $$"""{ "anyOf": [{{V1}}, {{V2}}] }""";
    public const string NoRequired = $$"""{ "properties": { "SchemaVersion": { "enum": [2] }, {{Head}}, "Currency": { "bsonType": "string" } } }""";
    public const string WrongCase = """{ "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "customer": { "bsonType": "string" }, "total": { "bsonType": "decimal" }, "currency": { "bsonType": "string" } } }""";
    public const string Pattern = $$"""{ "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "SchemaVersion": { "enum": [2] }, {{Head}}, "Currency": { "bsonType": "string", "pattern": "^[A-Z]{3}$" } } }""";

    public static Validator? Read(BsonDocument options)
    {
        if (!options.TryGetValue("validator", out var rule) || rule.AsBsonDocument.ElementCount == 0) return null;
        var unsupported = new SortedSet<string>(StringComparer.Ordinal);
        Schema? schema = null;
        foreach (var part in rule.AsBsonDocument)
            if (part.Name == "$jsonSchema") schema = Read(part.Value.AsBsonDocument, unsupported);
            else unsupported.Add(part.Name);
        return new(schema, options.GetValue("validationLevel", "strict").AsString,
            options.GetValue("validationAction", "error").AsString, unsupported.ToArray());
    }

    private static Schema Read(BsonDocument node, SortedSet<string> unsupported)
    {
        var schema = new Schema([], [], [], false, [], []);
        foreach (var part in node)
            switch (part.Name)
            {
                case "title" or "description": break;
                case "bsonType":
                    schema = schema with { Types = part.Value.IsString ? [part.Value.AsString] : part.Value.AsBsonArray.Select(v => v.AsString).ToArray() };
                    break;
                case "required": schema = schema with { Required = part.Value.AsBsonArray.Select(v => v.AsString).ToArray() }; break;
                case "additionalProperties" when part.Value.IsBoolean: schema = schema with { Closed = !part.Value.AsBoolean }; break;
                case "enum" when part.Value.AsBsonArray.All(v => v.IsInt32):
                    schema = schema with { Values = part.Value.AsBsonArray.Select(v => v.AsInt32).ToArray() };
                    break;
                case "anyOf": schema = schema with { AnyOf = part.Value.AsBsonArray.Select(v => Read(v.AsBsonDocument, unsupported)).ToArray() }; break;
                case "properties":
                    schema = schema with { Properties = part.Value.AsBsonDocument.Select(p => new Property(p.Name, Read(p.Value.AsBsonDocument, unsupported))).ToArray() };
                    break;
                default: unsupported.Add(part.Name); break;
            }
        return schema;
    }
}
