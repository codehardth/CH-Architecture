using KeySpace;

// Seed runs as the services before the snapshot. Consequence shows what that state lets a client do.
public sealed record Trial(string Name, string Expected, string Outcome, Func<RedisLab, Task>? Seed = null,
    Func<RedisLab, Task<string>>? Consequence = null, string? Orders = null, string? Billing = null,
    string? Default = null, Func<Declaration, Declaration>? Declare = null);

public sealed record Price(decimal Amount, string Currency);

public static class Cases
{
    // -@dangerous removes FLUSHDB, KEYS and CONFIG. SCAN and RANDOMKEY sit in other categories.
    // +@write also grants FUNCTION FLUSH and FUNCTION LOAD, which change functions of the whole server.
    public const string Commands = "+@read +@write +@connection -@dangerous -@scripting -scan -randomkey";
    public const string Shared = "%R~catalog:price:* %R~catalog:page:*";
    public const string Orders = $"{Commands} ~orders:* {Shared}";

    private static Task<string> ReadPrice(RedisLab lab) => lab.Try("orders", async db =>
    {
        var price = System.Text.Json.JsonSerializer.Deserialize<Price>((string)(await db.StringGetAsync("catalog:price:1"))!)!;
        return FormattableString.Invariant($"orders read Amount={price.Amount} Currency={price.Currency ?? "null"}");
    });

    private static Task<string> ReadPage(RedisLab lab) => lab.Try("orders", async _ =>
        "orders read " + System.Text.Encoding.UTF8.GetString((await lab.Cache("orders", "catalog:page:").GetAsync("1", default))!));

    private static Task<string> Overwrite(RedisLab lab) => lab.Try("orders", async db =>
    {
        await db.StringSetAsync("catalog:price:1", "{}", expiry: null, keepTtl: true);
        return "orders replaced catalog:price:1";
    });

    private static Task<string> Flush(RedisLab lab) => lab.Try("orders", async db =>
    {
        await db.ExecuteAsync("FLUSHDB");
        return $"orders ran FLUSHDB, keys left {await lab.Count()}";
    });

    private static Declaration SlidingPages(Declaration d) => d with
    {
        Services = d.Services.Select(s => s with
        {
            Families = s.Families.Select(f => f.Prefix == "catalog:page:" ? f with { Sliding = true } : f).ToArray()
        }).ToArray()
    };

    private static Task SlidingPage(RedisLab lab) => SlidingPage(lab, TimeSpan.FromMinutes(20));
    private static async Task SlidingPage(RedisLab lab, TimeSpan time)
    {
        await lab.As("catalog").KeyDeleteAsync("catalog:page:1");
        await lab.Cache("catalog", "catalog:page:").SetAsync("1", "page"u8.ToArray(),
            new() { SlidingExpiration = time }, default);
    }

    public static readonly Trial[] All = [
        new("baseline", "", "orders read Amount=42.5 Currency=THB", Consequence: ReadPrice),

        // Permissions
        new("all keys", "ForeignRead:orders *;ForeignWrite:orders *", "orders replaced catalog:price:1",
            Orders: $"{Commands} ~*", Consequence: Overwrite),
        new("prefix without its separator", "ForeignRead:orders orders*;ForeignWrite:orders orders*",
            "orders wrote orders-archive:1", Orders: $"{Commands} ~orders* {Shared}",
            Consequence: lab => lab.Try("orders", async db =>
            {
                await db.StringSetAsync("orders-archive:1", "x");
                return "orders wrote orders-archive:1";
            })),
        new("shared prefix granted for writes", "ForeignWrite:orders catalog:price:*",
            "orders replaced catalog:price:1", Orders: $"{Commands} ~orders:* ~catalog:price:* %R~catalog:page:*",
            Consequence: Overwrite),
        new("undeclared reader", "ForeignRead:orders billing:*", "orders read amount=900",
            Orders: $"{Orders} %R~billing:*",
            Consequence: lab => lab.Try("orders", async db =>
                "orders read amount=" + await db.HashGetAsync("billing:invoice:1", "amount"))),
        new("selector adds a write", "ForeignWrite:orders catalog:price:*", "orders replaced catalog:price:1",
            Orders: $"{Orders} (+set ~catalog:price:*)", Consequence: Overwrite),
        new("command without a key", "KeylessWrite:orders flushall;KeylessWrite:orders flushdb",
            "orders ran FLUSHDB, keys left 0", Orders: $"{Orders} +flushdb +flushall",
            Consequence: Flush),
        new("category restores a command", "KeylessWrite:orders flushall;KeylessWrite:orders flushdb;KeylessWrite:orders swapdb;KeylessWrite:orders trimslots;" +
            "?KeyNamesVisible:orders bless|scan;?KeyNamesVisible:orders keys;?KeyNamesVisible:orders randomkey;?KeyNamesVisible:orders scan",
            "orders ran FLUSHDB, keys left 0", Orders: $"{Orders} +@keyspace", Consequence: Flush),
        new("server functions left writable", "KeylessWrite:orders function|delete;KeylessWrite:orders function|flush;" +
            "KeylessWrite:orders function|load;KeylessWrite:orders function|restore", "orders ran FUNCTION FLUSH",
            Orders: Orders.Replace(" -@scripting", "", StringComparison.Ordinal),
            Consequence: lab => lab.Try("orders", async db =>
            {
                await db.ExecuteAsync("FUNCTION", "FLUSH");
                return "orders ran FUNCTION FLUSH";
            })),
        new("account can change its own rules", "AdministrativeCommand:orders acl", "orders read amount=900 after granting itself ~*",
            Orders: $"{Orders} +acl",
            Consequence: lab => lab.Try("orders", async db =>
            {
                await db.ExecuteAsync("ACL", "SETUSER", "orders", "~*");
                return $"orders read amount={await db.HashGetAsync("billing:invoice:1", "amount")} after granting itself ~*";
            })),
        new("selector adds a write category", "ForeignWrite:orders catalog:price:*", "orders replaced catalog:price:1",
            Orders: $"{Orders} (+@string ~catalog:price:*)", Consequence: Overwrite),
        new("key names listed", "?KeyNamesVisible:orders scan", "orders listed billing:invoice:1, value denied",
            Orders: $"{Orders} +scan",
            Consequence: async lab =>
            {
                var names = await lab.Scan("orders");
                var value = await lab.Try("orders", async db => (string)(await db.HashGetAsync("billing:invoice:1", "amount"))!);
                return $"orders listed {names.Single(n => n.StartsWith("billing:", StringComparison.Ordinal))}, value {value}";
            }),
        new("default account left open", "UndeclaredAccount:default", "anonymous read amount=900",
            Default: "reset on nopass ~* +@all",
            Consequence: lab => lab.Try("default", async db =>
                "anonymous read amount=" + await db.HashGetAsync("billing:invoice:1", "amount"))),
        new("misspelled prefix",
            "ForeignRead:billing biling:*;ForeignWrite:billing biling:*;OwnerReadDenied:billing:invoice:;" +
            "OwnerWriteDenied:billing:invoice:", "denied", Billing: $"{Commands} ~biling:*",
            Consequence: lab => lab.Try("billing", async db =>
                (string)(await db.HashGetAsync("billing:invoice:1", "amount"))!)),
        new("missing account", "MissingAccount:billing", "sign-in refused", Billing: "reset",
            Consequence: lab => lab.Try("billing", async db => (string)(await db.HashGetAsync("billing:invoice:1", "amount"))!)),
        new("account without a password", "NoPassword:billing", "any password read amount=900",
            Billing: $"nopass {Commands} ~billing:*",
            Consequence: lab => lab.SignIn("billing", "wrong", async db =>
                "any password read amount=" + await db.HashGetAsync("billing:invoice:1", "amount"))),
        new("declared reader without a grant", "ReaderDenied:orders catalog:price:", "denied",
            Orders: $"{Commands} ~orders:* %R~catalog:page:*", Consequence: ReadPrice),
        new("pattern outside the model", "?UnsupportedRule:orders", "orders replaced catalog:price:1",
            Orders: $"{Orders} ~catalo[g]:price:*", Consequence: Overwrite),

        // Sliding expiry turns a read into a write
        new("sliding entry shared for reading", "SlidingRefreshDenied:orders catalog:page:", "denied",
            Seed: SlidingPage, Declare: SlidingPages, Consequence: ReadPage),
        new("sliding entry with a refresh grant", "", "orders read page", Seed: SlidingPage, Declare: SlidingPages,
            Orders: $"{Orders} (+expire +pexpire %W~catalog:page:*)", Consequence: ReadPage),
        new("refresh grant without PEXPIRE", "SlidingRefreshDenied:orders catalog:page:", "denied",
            Seed: lab => SlidingPage(lab, TimeSpan.FromSeconds(90.5)), Declare: SlidingPages,
            Orders: $"{Orders} (+expire %W~catalog:page:*)", Consequence: ReadPage),

        // Expiry
        new("write without expiry", "MissingExpiry:orders:cart:2", "expiry none",
            Seed: async lab => await lab.As("orders").StringSetAsync("orders:cart:2", """{"Id":2,"Total":5}"""),
            Consequence: lab => lab.Expiry("orders:cart:2")),
        new("overwrite drops expiry", "MissingExpiry:orders:cart:1", "expiry none",
            Seed: async lab => await lab.As("orders").StringSetAsync("orders:cart:1", """{"Id":1,"Total":6}"""),
            Consequence: lab => lab.Expiry("orders:cart:1")),
        new("overwrite keeps expiry", "", "expiry 1800",
            Seed: async lab => await lab.As("orders").StringSetAsync("orders:cart:1", """{"Id":1,"Total":6}""", expiry: null, keepTtl: true),
            Consequence: lab => lab.Expiry("orders:cart:1")),
        new("counter recreated after expiry", "MissingExpiry:orders:rate:1", "expiry none",
            Seed: async lab =>
            {
                await lab.Expire("orders:rate:1");
                await lab.As("orders").StringIncrementAsync("orders:rate:1");
            }, Consequence: lab => lab.Expiry("orders:rate:1")),
        new("expiry above the limit", "ExpiryTooLong:catalog:price:1", "expiry 86400",
            Seed: async lab => await lab.As("catalog").KeyExpireAsync("catalog:price:1", TimeSpan.FromDays(1)),
            Consequence: lab => lab.Expiry("catalog:price:1")),
        new("durable counter expires", "UnexpectedExpiry:orders:sequence:invoice", "next number 1 after 1000",
            Seed: async lab => await lab.As("orders").KeyExpireAsync("orders:sequence:invoice", TimeSpan.FromHours(1)),
            Consequence: lab => lab.Try("orders", async db =>
            {
                var last = await db.StringGetAsync("orders:sequence:invoice");
                await lab.Expire("orders:sequence:invoice");
                return $"next number {await db.StringIncrementAsync("orders:sequence:invoice")} after {last}";
            })),
        new("only the fields expire", "?FieldExpiryOnly:billing:invoice:1", "expiry none",
            Seed: async lab =>
            {
                await lab.As("billing").KeyPersistAsync("billing:invoice:1");
                await lab.As("billing").HashFieldExpireAsync("billing:invoice:1", ["amount", "status"], TimeSpan.FromHours(1));
            }, Consequence: lab => lab.Expiry("billing:invoice:1")),

        // Stored format
        new("string where the reader expects a cache entry", "TypeMismatch:catalog:page:1", "WRONGTYPE",
            Seed: async lab =>
            {
                await lab.As("catalog").KeyDeleteAsync("catalog:page:1");
                await lab.As("catalog").StringSetAsync("catalog:page:1", "page", TimeSpan.FromMinutes(20));
            }, Consequence: ReadPage),
        new("field names change case", "FieldMismatch:catalog:price:1", "orders read Amount=0 Currency=null",
            Seed: async lab => await lab.As("catalog").StringSetAsync("catalog:price:1",
                """{"amount":42.5,"currency":"THB"}""", TimeSpan.FromHours(1)), Consequence: ReadPrice),
        new("binary replaces JSON", "FormatMismatch:catalog:price:1", "JsonException",
            // {"Amount":42.5,"Currency":"THB"} in MessagePack
            Seed: async lab => await lab.As("catalog").StringSetAsync("catalog:price:1",
                Convert.FromHexString("82A6416D6F756E74CB4045400000000000A843757272656E6379A3544842"), TimeSpan.FromHours(1)),
            Consequence: ReadPrice),

        // Keys that no family covers
        new("cache without its prefix, narrow grant", "", "denied",
            Consequence: lab => lab.Try("orders", async _ =>
            {
                await lab.Cache("orders", "").SetAsync("42", "x"u8.ToArray(), new() { SlidingExpiration = TimeSpan.FromMinutes(20) }, default);
                return "orders wrote 42";
            })),
        new("cache without its prefix, all keys", "ForeignRead:orders *;ForeignWrite:orders *;?UnownedKey:42", "expiry 1200",
            Orders: $"{Commands} ~*",
            Seed: async lab => await lab.Cache("orders", "").SetAsync("42", "x"u8.ToArray(),
                new() { SlidingExpiration = TimeSpan.FromMinutes(20) }, default),
            Consequence: lab => lab.Expiry("42")),
        new("undeclared family", "?UndeclaredFamily:orders:draft:1", "expiry none",
            Seed: async lab => await lab.As("orders").StringSetAsync("orders:draft:1", "x"),
            Consequence: lab => lab.Expiry("orders:draft:1")),
        new("second database", "?UnscannedDatabase:db1", "orders read Amount=1 from db1",
            Seed: async lab => await lab.As("catalog", 1).StringSetAsync("catalog:price:1", """{"Amount":1,"Currency":"THB"}"""),
            Consequence: lab => lab.Try("orders", async _ =>
                "orders read Amount=" + System.Text.Json.JsonSerializer.Deserialize<Price>(
                    (string)(await lab.As("orders", 1).StringGetAsync("catalog:price:1"))!)!.Amount + " from db1"))
    ];
}
