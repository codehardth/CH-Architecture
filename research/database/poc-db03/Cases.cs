using Documents;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

using Docs = MongoDB.Driver.IMongoCollection<MongoDB.Bson.BsonDocument>;

// Stored documents are written before the validator is installed, as when rules are added to a live collection.
public sealed record Trial(string Name, Writer[] Writers, Reader[] Readers, string? Validator, object[] Stored,
    string Expected, string Outcome, Func<Docs, Task<string>> Consequence, string Level = "strict", string Action = "error",
    int? SavedVersion = null);

public static class Cases
{
    private static readonly Writer W1 = Clients.Write("orders-1", new Writers.V1());
    private static readonly Writer W2 = Clients.Write("orders-2", new Writers.V2());
    // An optional field needs two samples, because the driver leaves it out when it is null.
    private static readonly Writer NoteEmpty = Clients.Write("orders-2-note", new Writers.V2NoteOmitted());
    private static readonly Writer NoteSet = Clients.Write("orders-2-note filled in", new Writers.V2NoteOmitted { Note = "hi" });
    private static readonly FilterDefinition<BsonDocument> First = new BsonDocument("_id", 1);

    public static async Task<string> Try(Func<Task<string>> action)
    {
        try { return await action(); }
        catch (MongoWriteException e) when (e.WriteError.Code == 121) { return "write rejected"; }
        catch (FormatException e) when (e.Message.Contains("does not match any field", StringComparison.Ordinal)) { return "read failed on an unknown field"; }
        catch (FormatException e) when (e.Message.Contains("is missing", StringComparison.Ordinal)) { return "read failed on a missing field"; }
        catch (FormatException) { return "read failed on a type"; }
    }

    private static Func<Docs, Task<string>> Read<T>(Func<T, string> show) => orders => Try(async () =>
        "read " + show(BsonSerializer.Deserialize<T>(await orders.Find(First).SingleAsync())));

    private static Func<Docs, Task<string>> Insert(object document) => orders => Try(async () =>
    {
        var value = document as BsonDocument ?? document.ToBsonDocument(document.GetType());
        value["_id"] = 99;
        await orders.InsertOneAsync(value);
        return "write accepted";
    });

    // The old version changes the customer and writes the whole document back.
    private static Func<Docs, Task<string>> Save<T>(Action<T> change) => orders => Try(async () =>
    {
        var typed = orders.Database.GetCollection<T>(orders.CollectionNamespace.CollectionName);
        var value = await typed.Find(new BsonDocument("_id", 1)).SingleAsync();
        change(value);
        await typed.ReplaceOneAsync(new BsonDocument("_id", 1), value);
        var after = await orders.Find(First).SingleAsync();
        return after.Contains("Currency") ? "Currency kept" : "Currency lost";
    });

    private static Func<Docs, Task<string>> Rename() => orders => Try(async () =>
    {
        await orders.UpdateOneAsync(First, new BsonDocument("$set", new BsonDocument("Customer", "Bob")));
        return "update accepted";
    });

    private static async Task<string> Sum(Docs orders)
    {
        var total = await orders.Aggregate<BsonDocument>(new[]
        {
            new BsonDocument("$group", new BsonDocument { ["_id"] = BsonNull.Value, ["sum"] = new BsonDocument("$sum", "$Total"), ["count"] = new BsonDocument("$sum", 1) })
        }).SingleAsync();
        return $"sum {total["sum"]} over {total["count"]} documents";
    }

    private static Reader Saves(Reader reader) => reader with { SavesWhole = true };
    private static readonly Reader Report = Clients.V2Default with { ServerNumbers = ["Total"] };
    private static readonly Func<Docs, Task<string>> ReadLoose = Read<Readers.V2Loose>(o => $"Total={o.Total} Currency={o.Currency ?? "null"}");
    private static readonly Func<Docs, Task<string>> ReadDefault = Read<Readers.V2Default>(o => $"Total={o.Total} Currency={o.Currency}");

    private static BsonDocument Raw(object document, Action<BsonDocument> change)
    {
        var value = document.ToBsonDocument(document.GetType());
        change(value);
        return value;
    }

    public static readonly Trial[] All = [
        new("one version", [W2], [Clients.V2Required], Validators.V2, [new Writers.V2()], "",
            "read Total=42.5 Currency=THB", Read<Readers.V2Required>(o => $"Total={o.Total} Currency={o.Currency}")),
        new("two versions side by side", [W1, W2], [Clients.V1Ignore, Clients.V2Default], Validators.Both,
            [new Writers.V1(), new Writers.V2()], "", "read Total=10 Currency=THB", ReadDefault),

        // Readers against stored documents
        new("old reader meets a new field", [W2], [Clients.V1Strict, Clients.V2Default], Validators.V2, [new Writers.V2()],
            "UnknownField:orders-1 Currency in v2", "read failed on an unknown field", Read<Readers.V1Strict>(o => $"Total={o.Total}")),
        new("new reader requires a field old documents lack", [W2], [Clients.V2Required], Validators.Both,
            [new Writers.V1(), new Writers.V2()], "MissingField:orders-2 Currency in v1", "read failed on a missing field",
            Read<Readers.V2Required>(o => $"Currency={o.Currency}")),
        new("same gap without a required mark", [W2], [Clients.V2Loose], Validators.Both, [new Writers.V1(), new Writers.V2()],
            "SilentDefault:orders-2-loose Currency in v1", "read Total=10 Currency=null", ReadLoose),
        new("total stored as text and as a number", [W2], [Report], null, [new Writers.V1Text(), new Writers.V2()],
            "NoValidator:;QueryTypeMismatch:orders-2-default Total string in v1", "sum 42.5 over 2 documents", Sum),
        new("same text read by the application", [W2], [Clients.V2Default], null, [new Writers.V1Text(), new Writers.V2()],
            "NoValidator:", "read Total=10 Currency=THB", ReadDefault),
        new("rollback leaves newer documents", [W1], [Clients.V1Ignore], Validators.Both, [Raw(new Writers.V2(), d => d["SchemaVersion"] = 3)],
            "StoredInvalid:v3;?UndeclaredVersion:v3", "write rejected", Rename()),
        new("documents older than the version field", [W2], [Clients.V2Default], Validators.V2, [Raw(new Writers.V2(), d => d.Remove("SchemaVersion"))],
            "MissingField:orders-2-default SchemaVersion in unversioned;StoredInvalid:unversioned;?MissingVersion:",
            "read failed on a missing field", ReadDefault),

        new("type the reader cannot convert", [W2], [Clients.V2Default], null, [Raw(new Writers.V2(), d => d["Total"] = true)],
            "NoValidator:;UnreadableType:orders-2-default Total bool in v2", "read failed on a type", ReadDefault),
        new("null stored in a required text", [W2], [Clients.V2Required], null, [Raw(new Writers.V2(), d => d["Currency"] = BsonNull.Value)],
            "NoValidator:;SilentDefault:orders-2 Currency null in v2", "read Currency=null",
            Read<Readers.V2Required>(o => $"Currency={o.Currency ?? "null"}")),
        new("null stored where the class has a default", [W2], [Clients.V2Default], null, [Raw(new Writers.V2(), d => d["Currency"] = BsonNull.Value)],
            "NoValidator:;SilentDefault:orders-2-default Currency null in v2", "read Currency=null",
            Read<Readers.V2Default>(o => $"Currency={o.Currency ?? "null"}")),
        new("version number stored as long", [W2], [Clients.V2Default], Validators.V2, [Raw(new Writers.V2(), d => d["SchemaVersion"] = 2L)],
            "", "update accepted", Rename()),

        // Writers against the validator
        new("validator still on the old version", [W2], [Clients.V2Default], Validators.V1, [new Writers.V1()],
            "WriterRejected:orders-2", "write rejected", Insert(new Writers.V2())),
        new("optional field written as null", [Clients.Write("orders-2-note", new Writers.V2Note())], [Clients.V2Default], Validators.V2,
            [new Writers.V2()], "WriterRejected:orders-2-note", "write rejected", Insert(new Writers.V2Note())),
        new("optional field left out", [NoteEmpty, NoteSet], [Clients.V2Default], Validators.V2,
            [new Writers.V2()], "", "write accepted", Insert(new Writers.V2NoteOmitted())),
        new("optional field unknown to the rule", [NoteEmpty, NoteSet], [Clients.V2Default], Validators.V2Closed,
            [new Writers.V2()], "WriterRejected:orders-2-note filled in", "write rejected", Insert(new Writers.V2NoteOmitted { Note = "hi" })),
        new("dates and object ids", [Clients.Write("orders-2-dated", new Writers.V2Dated())], [Clients.V2Default], Validators.Dated,
            [new Writers.V2Dated()], "", "write accepted", Insert(new Writers.V2Dated())),
        new("int becomes long", [Clients.Write("orders-2-quantity", new Writers.V2Long())], [Clients.V2Default], Validators.V2,
            [new Writers.V2()], "WriterRejected:orders-2-quantity", "write rejected", Insert(new Writers.V2Long())),

        // The validator against stored documents
        new("strict rule over old documents", [W2], [Clients.V2Default], Validators.V2, [new Writers.V1(), new Writers.V2()],
            "StoredInvalid:v1", "write rejected", Rename()),
        new("moderate rule over old documents", [W2], [Clients.V2Default], Validators.V2, [new Writers.V1(), new Writers.V2()],
            "?LegacyInvalid:v1", "update accepted", Rename(), "moderate"),
        new("moderate rule still checks inserts", [W2], [Clients.V2Default], Validators.V2, [new Writers.V2()],
            "", "write rejected", Insert(new Writers.V1()), "moderate"),

        // Rules that look active but let bad documents in
        new("violations only logged", [W2], [Clients.V2Default], Validators.V2, [new Writers.V2()], "ValidatorNotEnforced:strict warn",
            "write accepted", Insert(Raw(new Writers.V2(), d => d.Remove("Total"))), "strict", "warn"),
        new("properties without required", [W2], [Clients.V2Loose], Validators.NoRequired, [new Writers.V2()],
            "ValidatorAdmits:Currency missing for orders-2-loose;ValidatorAdmits:Customer missing for orders-2-loose;" +
            "ValidatorAdmits:SchemaVersion missing for orders-2-loose;ValidatorAdmits:Total missing for orders-2-loose", "write accepted", Insert(Raw(new Writers.V2(), d => d.Remove("Total")))),
        new("property names in the wrong case", [W2], [Clients.V2Required], Validators.WrongCase, [new Writers.V2()],
            "ValidatorAdmits:Currency bool for orders-2;ValidatorAdmits:Currency null for orders-2;ValidatorAdmits:Customer bool for orders-2;ValidatorAdmits:Customer null for orders-2;" +
            "ValidatorAdmits:SchemaVersion bool for orders-2;ValidatorAdmits:SchemaVersion null for orders-2;" +
            "ValidatorAdmits:Total bool for orders-2;ValidatorAdmits:Total null for orders-2",
            "write accepted", Insert(Raw(new Writers.V2(), d => d["Total"] = true))),
        new("version field not required", [W2], [Clients.V2Required], Validators.NoVersion, [new Writers.V2()],
            "ValidatorAdmits:SchemaVersion bool for orders-2;ValidatorAdmits:SchemaVersion missing for orders-2;ValidatorAdmits:SchemaVersion null for orders-2",
            "write accepted", Insert(Raw(new Writers.V2(), d => d.Remove("SchemaVersion")))),
        new("open rule with a strict reader", [W1], [Clients.V1Strict], Validators.V1Open, [new Writers.V1()],
            "ValidatorAdmits:unknown field for orders-1", "write accepted", Insert(Raw(new Writers.V1(), d => d["Extra"] = "x"))),
        new("rule allows text in a summed field", [W2], [Report], Validators.TextTotal, [new Writers.V2()],
            "ValidatorAdmits:Total string for a sum by orders-2-default", "sum 42.5 over 2 documents",
            async orders =>
            {
                await Insert(Raw(new Writers.V2(), d => d["Total"] = "10"))(orders);
                return await Sum(orders);
            }),
        new("readers only", [], [Clients.V2Loose], Validators.NoRequired, [new Writers.V2()],
            "ValidatorAdmits:Currency missing for orders-2-loose;ValidatorAdmits:Customer missing for orders-2-loose;" +
            "ValidatorAdmits:SchemaVersion missing for orders-2-loose;ValidatorAdmits:Total missing for orders-2-loose",
            "write accepted", Insert(Raw(new Writers.V2(), d => d.Remove("Total")))),
        new("rule nested inside a property", [W2], [Clients.V2Default], Validators.Nested, [new Writers.V2()], "?UnsupportedValidator:anyOf",
            "write rejected", Insert(new Writers.V2())),
        new("rule outside the model", [W2], [Clients.V2Default], Validators.Pattern, [new Writers.V2()], "?UnsupportedValidator:pattern",
            "write rejected", Insert(new Writers.V2 { Currency = "baht" })),
        new("write that bypasses the rule", [W2], [Clients.V2Default], Validators.V2, [new Writers.V2()], "", "bypass accepted",
            async orders =>
            {
                await orders.InsertOneAsync(new BsonDocument("_id", 98), new InsertOneOptions { BypassDocumentValidation = true });
                return "bypass accepted";
            }),

        // An old version that saves what it read
        new("old version saves the whole document", [W2], [Saves(Clients.V1Ignore), Clients.V2Default], Validators.Both, [new Writers.V2()],
            "LostOnSave:orders-1-ignore Currency in v2;SaveRejected:orders-1-ignore from v2", "write rejected", Save<Readers.V1Ignore>(o => o.Customer = "Bob")),
        new("same save, version number rewritten", [W2], [Saves(Clients.V1Ignore), Clients.V2Default], Validators.Both, [new Writers.V2()],
            "LostOnSave:orders-1-ignore Currency in v2", "Currency lost", Save<Readers.V1Ignore>(o => (o.Customer, o.SchemaVersion) = ("Bob", 1)), SavedVersion: 1),
        new("new version saves an old document", [W1, W2], [Clients.V1Ignore, Saves(Clients.V2Default)], Validators.Both,
            [new Writers.V1(), new Writers.V2()], "SaveRejected:orders-2-default from v1", "write rejected", Save<Readers.V2Default>(o => o.Customer = "Bob")),
        new("moderate rule and a whole save", [W2], [Saves(Clients.V2Default)], Validators.V2, [new Writers.V1(), new Writers.V2()],
            "?LegacyInvalid:v1", "Currency kept", Save<Readers.V2Default>(o => o.Customer = "Bob"), "moderate"),
        new("raised version meets a strict old reader", [W1], [Clients.V1Strict, Saves(Clients.V2Default)], Validators.Both, [new Writers.V1()],
            "UnknownField:orders-1 Currency in v2", "read failed on an unknown field",
            async orders =>
            {
                await Save<Readers.V2Default>(o => (o.Customer, o.SchemaVersion) = ("Bob", 2))(orders);
                return await Read<Readers.V1Strict>(o => $"Total={o.Total}")(orders);
            }, SavedVersion: 2),
        new("whole save beside a nested document", [W2], [Saves(Clients.V1Keep)], null, [Raw(new Writers.V2(), d => d["Address"] = new BsonDocument("Zip", "10110"))],
            "NoValidator:", "Currency kept", Save<Readers.V1Keep>(o => o.Customer = "Bob")),
        new("old version keeps unknown fields", [W2], [Saves(Clients.V1Keep), Clients.V2Default], Validators.Both, [new Writers.V2()],
            "", "Currency kept", Save<Readers.V1Keep>(o => o.Customer = "Bob")),
        new("old version updates one field", [W2], [Clients.V1Ignore, Clients.V2Default], Validators.Both, [new Writers.V2()],
            "", "update accepted", Rename())
    ];
}
