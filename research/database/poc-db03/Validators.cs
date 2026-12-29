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
    public const string V2Closed = $$"""{ "additionalProperties": false, "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "SchemaVersion": { "enum": [2] }, {{Head}}, "Currency": { "bsonType": "string" } } }""";
    public const string V1Open = $$"""{ "required": ["_id", "SchemaVersion", "Customer", "Total"], "properties": { "SchemaVersion": { "enum": [1] }, {{Head}} } }""";
    public const string NoVersion = $$"""{ "required": ["_id", "Customer", "Total", "Currency"], "properties": { {{Head}}, "Currency": { "bsonType": "string" } } }""";
    public const string TextTotal = """{ "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "SchemaVersion": { "enum": [2] }, "Customer": { "bsonType": "string" }, "Total": { "bsonType": ["decimal", "string"] }, "Currency": { "bsonType": "string" } } }""";
    public const string Dated = """{ "bsonType": "object", "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency", "At", "Ref"], "properties": { "SchemaVersion": { "enum": [2] }, "Customer": { "bsonType": "string" }, "Total": { "bsonType": "number" }, "Currency": { "bsonType": "string" }, "At": { "bsonType": "date" }, "Ref": { "bsonType": "objectId" } } }""";
    public const string Nested = $$"""{ "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "SchemaVersion": { "enum": [2] }, {{Head}}, "Currency": { "anyOf": [{ "bsonType": "int" }] } } }""";
    public const string Pattern = $$"""{ "required": ["_id", "SchemaVersion", "Customer", "Total", "Currency"], "properties": { "SchemaVersion": { "enum": [2] }, {{Head}}, "Currency": { "bsonType": "string", "pattern": "^[A-Z]{3}$" } } }""";

    public static Validator? Read(BsonDocument options)
    {
        if (!options.TryGetValue("validator", out var rule) || rule.AsBsonDocument.ElementCount == 0) return null;
        var unsupported = new SortedSet<string>(StringComparer.Ordinal);
        Schema? schema = null;
        foreach (var part in rule.AsBsonDocument)
            if (part.Name == "$jsonSchema") schema = Read(part.Value.AsBsonDocument, unsupported, null);
            else unsupported.Add(part.Name);
        return new(schema, options.GetValue("validationLevel", "strict").AsString,
            options.GetValue("validationAction", "error").AsString, unsupported.ToArray());
    }

    // Only a type, or a list of version numbers, is understood below a property. The rest goes to review.
    private static Schema Read(BsonDocument node, SortedSet<string> unsupported, string? property)
    {
        var schema = new Schema([], [], [], false, [], []);
        foreach (var part in node)
            switch (part.Name)
            {
                case "title" or "description": break;
                case "bsonType" when property != null || part.Value == "object":
                    schema = schema with { Types = part.Value.IsString ? [part.Value.AsString] : part.Value.AsBsonArray.Select(v => v.AsString).ToArray() };
                    break;
                case "required" when property == null: schema = schema with { Required = part.Value.AsBsonArray.Select(v => v.AsString).ToArray() }; break;
                case "additionalProperties" when property == null && part.Value.IsBoolean: schema = schema with { Closed = !part.Value.AsBoolean }; break;
                case "enum" when property == "SchemaVersion" && part.Value.AsBsonArray.All(v => Clients.Whole(v) != null):
                    schema = schema with { Values = part.Value.AsBsonArray.Select(v => Clients.Whole(v)!.Value).ToArray() };
                    break;
                case "anyOf" when property == null: schema = schema with { AnyOf = part.Value.AsBsonArray.Select(v => Read(v.AsBsonDocument, unsupported, null)).ToArray() }; break;
                case "properties" when property == null:
                    schema = schema with { Properties = part.Value.AsBsonDocument.Select(p => new Property(p.Name, Read(p.Value.AsBsonDocument, unsupported, p.Name))).ToArray() };
                    break;
                default: unsupported.Add(part.Name); break;
            }
        return schema;
    }
}
