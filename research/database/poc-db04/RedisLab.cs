using KeySpace;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using StackExchange.Redis;
using System.Text.Json;

public sealed record CaptureResult(string Name, Snapshot Observed, string Outcome);
public sealed record Capture(string Server, Category[] Categories, CaptureResult[] Samples);

public sealed class RedisLab : IAsyncDisposable
{
    private const string Operator = "db04-lab";
    private const string Secret = "db04";
    private static readonly string[] Accounts = ["orders", "catalog", "billing"];
    private readonly string _endpoint;
    private readonly ConnectionMultiplexer _admin;
    private readonly Dictionary<string, ConnectionMultiplexer> _clients = [];
    private readonly List<RedisCache> _caches = [];

    private RedisLab(string endpoint, ConnectionMultiplexer admin) => (_endpoint, _admin) = (endpoint, admin);

    // AllowAdmin turns off the client library's own guard, so FLUSHDB tests the server's rules.
    private static ConfigurationOptions Options(string endpoint, string? user) => new()
    {
        EndPoints = { endpoint }, User = user, Password = user == null ? null : Secret, AllowAdmin = true,
        AbortOnConnectFail = true, ConnectRetry = 0, ConnectTimeout = 3000, SyncTimeout = 3000, AsyncTimeout = 3000
    };

    public IDatabase Admin => _admin.GetDatabase(0);
    public IDatabase As(string user, int database = 0)
    {
        if (!_clients.TryGetValue(user, out var client))
            _clients[user] = client = ConnectionMultiplexer.Connect(Options(_endpoint, user == "default" ? null : user));
        return client.GetDatabase(database);
    }

    public RedisCache Cache(string user, string prefix)
    {
        As(user);
        var cache = new RedisCache(new RedisCacheOptions
        {
            InstanceName = prefix, ConnectionMultiplexerFactory = () => Task.FromResult<IConnectionMultiplexer>(_clients[user])
        });
        _caches.Add(cache);
        return cache;
    }

    public async Task<long> Count() => (long)await Admin.ExecuteAsync("DBSIZE");

    public async Task<string> Expiry(string key)
    {
        var left = await Admin.KeyTimeToLiveAsync(key);
        return left == null ? "expiry none" : $"expiry {Seconds(left.Value)}";
    }

    // Shortens the wait only. Redis itself removes the key.
    public async Task Expire(string key)
    {
        await Admin.KeyExpireAsync(key, TimeSpan.FromMilliseconds(1));
        while (await Admin.KeyExistsAsync(key)) await Task.Delay(2);
    }

    public async Task<string> Try(string user, Func<IDatabase, Task<string>> action)
    {
        try { return await action(As(user)); }
        catch (RedisServerException e) when (e.Message.Contains("NOPERM", StringComparison.Ordinal)) { return "denied"; }
        catch (RedisServerException e) when (e.Message.Contains("WRONGTYPE", StringComparison.Ordinal)) { return "WRONGTYPE"; }
        catch (JsonException) { return "JsonException"; }
        catch (RedisConnectionException e) when (e.ToString().Contains("WRONGPASS", StringComparison.Ordinal) ||
            e.FailureType == ConnectionFailureType.AuthenticationFailure) { return "sign-in refused"; }
    }

    public async Task<string> SignIn(string user, string password, Func<IDatabase, Task<string>> action)
    {
        var options = Options(_endpoint, user);
        options.Password = password;
        await using var client = await ConnectionMultiplexer.ConnectAsync(options);
        return await action(client.GetDatabase(0));
    }

    public async Task<string[]> Scan(string user, int database = 0)
    {
        var names = new List<string>();
        var cursor = "0";
        do
        {
            var page = (RedisResult[])(await (user == Operator ? _admin.GetDatabase(database) : As(user, database))
                .ExecuteAsync("SCAN", cursor, "COUNT", "100"))!;
            cursor = (string)page[0]!;
            names.AddRange((string[])page[1]!);
        } while (cursor != "0");
        return names.Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    private static int Seconds(TimeSpan left) => (int)Math.Ceiling(left.TotalSeconds / 10) * 10;

    // Rules end with a selector or a bare token, and only a selector contains spaces.
    private static object[] Rules(string text)
    {
        var parts = new List<object>();
        foreach (var piece in text.Split('(', ')').Select((value, i) => (value, i)))
            if (piece.i % 2 == 1) parts.Add($"({piece.value})");
            else parts.AddRange(piece.value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return parts.ToArray();
    }

    private Task SetUser(string name, string rules) => Admin.ExecuteAsync("ACL", ["SETUSER", name, .. Rules(rules)]);

    private async Task Install(Trial trial)
    {
        foreach (var client in _clients.Values) await client.DisposeAsync();
        _clients.Clear();
        await Admin.ExecuteAsync("FLUSHALL");
        string Grant(string rules) => rules == "reset" ? rules : $"reset on >{Secret} {rules}";
        await SetUser("orders", Grant(trial.Orders ?? Cases.Orders));
        await SetUser("catalog", Grant($"{Cases.Commands} ~catalog:*"));
        // The seed always uses the reference grant. The trial's own grant is installed before the snapshot.
        await SetUser("billing", Grant($"{Cases.Commands} ~billing:*"));
        await SetUser("default", trial.Default ?? "reset");

        var orders = As("orders");
        await orders.StringSetAsync("orders:cart:1", """{"Id":1,"Total":5}""", TimeSpan.FromMinutes(30));
        await orders.StringSetAsync("orders:rate:1", 1, TimeSpan.FromMinutes(1));
        await orders.StringSetAsync("orders:sequence:invoice", 1000);
        await Cache("orders", "orders:session:").SetAsync("1", "s"u8.ToArray(),
            new() { SlidingExpiration = TimeSpan.FromMinutes(20) }, default);
        await As("catalog").StringSetAsync("catalog:price:1", JsonSerializer.Serialize(new Price(42.5m, "THB")), TimeSpan.FromHours(1));
        await Cache("catalog", "catalog:page:").SetAsync("1", "page"u8.ToArray(),
            new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(20) }, default);
        await As("billing").HashSetAsync("billing:invoice:1", [new("amount", 900), new("status", "open")]);
        await As("billing").KeyExpireAsync("billing:invoice:1", TimeSpan.FromDays(1));
        if (trial.Seed != null) await trial.Seed(this);
        if (trial.Billing != null) await SetUser("billing", Grant(trial.Billing));
        if (trial.Billing == "reset" && _clients.Remove("billing", out var old)) await old.DisposeAsync();
    }

    private static Dictionary<string, RedisResult> Map(RedisResult value) =>
        ((RedisResult[])value!).Chunk(2).ToDictionary(p => (string)p[0]!, p => p[1], StringComparer.Ordinal);

    private static KeyRule Key(string text) => text switch
    {
        ['~', ..] => new(text[1..], true, true),
        ['%', .. var rest] when rest.IndexOf('~') is > 0 and var i => new(rest[(i + 1)..],
            rest[..i].Contains('R'), rest[..i].Contains('W')),
        _ => throw new InvalidDataException($"Unknown key rule {text}")
    };

    private static Selector ReadSelector(Dictionary<string, RedisResult> fields) => new(
        ((string)fields["commands"]!).Split(' ', StringSplitOptions.RemoveEmptyEntries),
        ((string)fields["keys"]!).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Key).ToArray());

    private async Task<Account[]> ReadAccounts()
    {
        var accounts = new List<Account>();
        foreach (var name in ((string[])(await Admin.ExecuteAsync("ACL", "USERS"))!).Order(StringComparer.Ordinal))
        {
            var fields = Map(await Admin.ExecuteAsync("ACL", "GETUSER", name));
            var flags = (string[])fields["flags"]!;
            accounts.Add(new(name, flags.Contains("on"), flags.Contains("nopass"),
                [ReadSelector(fields), .. ((RedisResult[])fields["selectors"]!).Select(s => ReadSelector(Map(s)))]));
        }
        return accounts.ToArray();
    }

    // The official image loads modules that a plain build lacks. Their commands stay outside this experiment.
    // COMMAND LIST hides internal ones such as topk._add_seeded, but every module command with a dot is caught by name.
    private async Task<Category[]> ReadCategories()
    {
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in (RedisResult[])(await Admin.ExecuteAsync("MODULE", "LIST"))!)
            modules.UnionWith((string[])(await Admin.ExecuteAsync("COMMAND", "LIST", "FILTERBY", "MODULE", (string)Map(module)["name"]!))!);
        var categories = new List<Category>();
        foreach (var name in ((string[])(await Admin.ExecuteAsync("ACL", "CAT"))!).Order(StringComparer.Ordinal))
            categories.Add(new(name, ((string[])(await Admin.ExecuteAsync("ACL", "CAT", name))!)
                .Where(command => !command.Contains('.') && !modules.Contains(command)).Order(StringComparer.Ordinal).ToArray()));
        // A category that only a module fills is left out. A rule that names it goes to review.
        return categories.Where(c => c.Commands.Length > 0).ToArray();
    }

    private async Task<Entry> ReadEntry(string key)
    {
        var type = (await Admin.KeyTypeAsync(key)).ToString().ToLowerInvariant();
        var left = await Admin.KeyTimeToLiveAsync(key);
        string[] fields = [];
        var format = "opaque";
        long[] fieldTimes = [];
        if (type == "hash")
        {
            fields = (await Admin.HashKeysAsync(key)).Select(f => (string)f!).Order(StringComparer.Ordinal).ToArray();
            format = fields is ["absexp", "data", "sldexp"] ? "distributed-cache" : "fields";
            fieldTimes = await Admin.HashFieldGetTimeToLiveAsync(key, fields.Select(f => (RedisValue)f).ToArray());
        }
        else if (type == "string")
        {
            var value = await Admin.StringGetAsync(key);
            if (long.TryParse((string?)value, out _)) format = "integer";
            else
                try
                {
                    using var document = JsonDocument.Parse((ReadOnlyMemory<byte>)value);
                    if (document.RootElement.ValueKind == JsonValueKind.Object)
                        (format, fields) = ("json", document.RootElement.EnumerateObject().Select(p => p.Name)
                            .Order(StringComparer.Ordinal).ToArray());
                }
                catch (JsonException) { }
        }
        return new(0, key, type, format, fields, left == null ? null : Seconds(left.Value),
            fieldTimes.Length > 0 && fieldTimes.All(t => t > 0), fieldTimes.Any(t => t > 0));
    }

    private async Task<Snapshot> Discover(Category[] categories)
    {
        var entries = new List<Entry>();
        foreach (var key in await Scan(Operator)) entries.Add(await ReadEntry(key));
        var populated = ((string)(await Admin.ExecuteAsync("INFO", "keyspace"))!).Split('\n')
            .Where(l => l.StartsWith("db", StringComparison.Ordinal)).Select(l => int.Parse(l[2..l.IndexOf(':')])).ToArray();
        return new(await ReadAccounts(), categories, entries.ToArray(), [0], populated);
    }

    // The server answers the same question as the model, without running the command.
    private async Task<int> CompareDryRuns(string trial, Snapshot observed)
    {
        (string Command, string[] Tail, Access Access)[] keyed = [
            ("get", [], Access.Read), ("hmget", ["f"], Access.Read), ("hgetall", [], Access.Read),
            ("set", ["v"], Access.Write), ("hset", ["f", "v"], Access.Write), ("del", [], Access.Write),
            ("expire", ["9"], Access.Write), ("incr", [], Access.ReadWrite), ("getdel", [], Access.ReadWrite)
        ];
        string[] keys = ["orders:cart:1", "orders-archive:1", "orders", "catalog:price:1", "catalog:page:1",
            "billing:invoice:1", "biling:1", "42"];
        (string Command, string[] Tail)[] keyless = [("flushdb", []), ("flushall", []), ("swapdb", ["0", "1"]),
            ("scan", ["0"]), ("keys", ["*"]), ("randomkey", []), ("shutdown", []), ("debug", ["x"]), ("monitor", []), ("slaveof", ["no", "one"]), ("bgsave", []),
            ("function|flush", []), ("script|flush", []), ("config|get", ["port"]), ("acl|list", []), ("client|kill", ["x"]),
            ("client|setname", ["x"])];
        var count = 0;
        foreach (var account in observed.Accounts.Where(a => Accounts.Contains(a.Name)))
        {
            if (account.Selectors.Any(s => !Permissions.Understood(s, observed.Categories))) continue;
            async Task Check(string command, string? key, string[] tail, Access access)
            {
                string[] call = ["DRYRUN", account.Name, .. command.Split('|'), .. key == null ? [] : new[] { key }, .. tail];
                var allowed = (string?)await Admin.ExecuteAsync("ACL", call.Cast<object>().ToArray()) == "OK";
                // DRYRUN ignores the on and off flag, so compare the grants of an enabled copy.
                if (allowed != Permissions.Allows(account with { Enabled = true }, command, key, access, observed.Categories))
                    throw new InvalidOperationException($"{trial}. Redis says {allowed} for {string.Join(' ', call)}");
                count++;
            }
            foreach (var probe in keyed)
                foreach (var key in keys) await Check(probe.Command, key, probe.Tail, probe.Access);
            foreach (var probe in keyless) await Check(probe.Command, null, probe.Tail, Access.Read);
        }
        return count;
    }

    public static async Task<Capture> Run()
    {
        var endpoint = Environment.GetEnvironmentVariable("DB04_REDIS") ?? "";
        if (!endpoint.StartsWith("127.0.0.1:", StringComparison.Ordinal))
            throw new ArgumentException("Set DB04_REDIS to a disposable server on 127.0.0.1");
        await using (var first = await ConnectionMultiplexer.ConnectAsync(Options(endpoint, null)))
        {
            if (((string)(await first.GetDatabase().ExecuteAsync("INFO", "keyspace"))!).Contains("keys=", StringComparison.Ordinal))
                throw new InvalidOperationException("The server holds keys. This lab deletes all data, so start an empty one");
            await first.GetDatabase().ExecuteAsync("ACL", "SETUSER", Operator, "reset", "on", ">" + Secret, "~*", "&*", "+@all");
        }
        await using var lab = new RedisLab(endpoint, await ConnectionMultiplexer.ConnectAsync(Options(endpoint, Operator)));
        try
        {
            var categories = await lab.ReadCategories();
            var samples = new List<CaptureResult>();
            var probes = 0;
            foreach (var trial in Cases.All)
            {
                await lab.Install(trial);
                var observed = await lab.Discover(categories);
                probes += await lab.CompareDryRuns(trial.Name, observed);
                var outcome = trial.Consequence == null ? "" : await trial.Consequence(lab);
                samples.Add(new(trial.Name, observed with { Categories = [] }, outcome));
                Console.WriteLine($"{trial.Name}: {outcome}");
            }
            Console.WriteLine($"{probes} permission probes matched ACL DRYRUN");
            var version = ((string)(await lab.Admin.ExecuteAsync("INFO", "server"))!).Split("\r\n")
                .Single(l => l.StartsWith("redis_version:", StringComparison.Ordinal))[14..];
            return new(version, categories, samples.ToArray());
        }
        finally
        {
            await lab.Admin.ExecuteAsync("FLUSHALL");
            foreach (var name in Accounts) await lab.Admin.ExecuteAsync("ACL", "DELUSER", name);
            await lab.SetUser("default", "reset on nopass ~* &* +@all");
            // The operator's password is public, so remove the account too.
            await using var last = await ConnectionMultiplexer.ConnectAsync(Options(endpoint, null));
            await last.GetDatabase().ExecuteAsync("ACL", "DELUSER", Operator);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var cache in _caches) cache.Dispose();
        foreach (var client in _clients.Values) await client.DisposeAsync();
        await _admin.DisposeAsync();
    }
}
