namespace KeySpace;

public static class Ownership
{
    // These commands take no key argument, so key patterns never limit them.
    // Functions and cached scripts belong to the whole server, so changing them affects every service.
    private static string[] Destructive() => ["flushall", "flushdb", "function|delete", "function|flush", "function|load",
        "function|restore", "script|flush", "swapdb", "trimslots"];
    private static string[] Administrative(Category[] categories) =>
        categories.Where(c => c.Name == "admin").SelectMany(c => c.Commands).ToArray();
    private static string[] Listing() => ["bless|scan", "keys", "randomkey", "scan"];
    private static string[] Refresh() => ["expire", "expireat", "pexpire", "pexpireat"];
    // RedisCache sends PEXPIRE instead of EXPIRE when the time left has a fraction of a second.
    private static string[] SlidingRefresh() => ["expire", "pexpire"];

    private static bool Under(string text, string prefix) => text.StartsWith(prefix, StringComparison.Ordinal);

    private static bool Invalid(Declaration d) =>
        d.Services.Length == 0 ||
        d.Services.Select(s => s.Name).Distinct().Count() != d.Services.Length ||
        d.Services.Any(s => d.Operators.Any(o => o == s.Name)) ||
        d.Services.Any(s => s.Prefix.Length < 2 || s.Prefix[^1] != ':' || !Permissions.Supported(s.Prefix) ||
            s.Prefix.Any(c => c is '*' or '?') ||
            d.Services.Any(o => o.Name != s.Name && Under(o.Prefix, s.Prefix)) ||
            s.Families.Any(f => !Under(f.Prefix, s.Prefix) || f.Prefix[^1] != ':' ||
                f.Expiry == Expiry.Required && f.MaxSeconds < 1 ||
                s.Families.Count(o => Under(o.Prefix, f.Prefix)) != 1 ||
                f.Readers.Any(r => r == s.Name || !d.Services.Any(o => o.Name == r))));

    private static bool Invalid(Snapshot s) =>
        s.Accounts.Length == 0 || !s.Categories.Any(c => c.Name == "admin" && c.Commands.Length > 0) || s.ScannedDatabases.Length == 0 ||
        s.Accounts.Select(a => a.Name).Distinct().Count() != s.Accounts.Length ||
        s.Entries.Select(e => (e.Database, e.Key)).Distinct().Count() != s.Entries.Length ||
        s.Entries.Any(e => !s.ScannedDatabases.Any(n => n == e.Database));

    private static bool RunsAny(Selector selector, string category, Category[] categories) =>
        categories.Where(c => c.Name == category).SelectMany(c => c.Commands)
            .Any(command => Permissions.Runs(selector, command, categories));

    // A grant that can only move the expiry of a sliding entry is part of reading that entry.
    private static bool RefreshOnly(Selector selector, Category[] categories) =>
        !categories.Where(c => c.Name == "write").SelectMany(c => c.Commands)
            .Any(command => !Refresh().Any(r => r == command) && Permissions.Runs(selector, command, categories));

    private static Finding[] Outside(Declaration d, Service service, Selector selector, Category[] categories)
    {
        var shared = d.Services.SelectMany(s => s.Families).Where(f => f.Readers.Any(r => r == service.Name)).ToArray();
        var writes = RunsAny(selector, "write", categories);
        var reads = RunsAny(selector, "read", categories);
        var refresh = RefreshOnly(selector, categories);
        // An unsupported pattern is reported for review. The rest of the selector still counts.
        var keys = selector.Keys.Where(k => Permissions.Supported(k.Pattern)).ToArray();
        Finding?[] found = [
            .. keys.Where(k => k.Write && writes && !Owns(service, k) &&
                    !(refresh && shared.Any(f => f.Sliding && Under(Permissions.Literal(k.Pattern), f.Prefix))))
                .Select(k => new Finding("ForeignWrite", service.Name + " " + k.Pattern)).ToArray(),
            .. keys.Where(k => k.Read && reads && !Owns(service, k) &&
                    !shared.Any(f => Under(Permissions.Literal(k.Pattern), f.Prefix)))
                .Select(k => new Finding("ForeignRead", service.Name + " " + k.Pattern)).ToArray()
        ];
        return found.OfType<Finding>().ToArray();
    }

    private static bool Owns(Service service, KeyRule rule) => Under(Permissions.Literal(rule.Pattern), service.Prefix);

    private static Finding[] Keyless(Account account, string[] commands, string code, Category[] categories) =>
        commands.Where(c => Permissions.Allows(account, c, null, Access.Read, categories))
            .Select(c => new Finding(code, account.Name + " " + (code == "AdministrativeCommand" ? c.Split('|')[0] : c))).ToArray();

    // The service must still be able to do its own work and read what others share with it.
    private static Finding[] Missing(Declaration d, Service service, Account account, Category[] categories) => [
        .. service.Families.SelectMany(f => OwnerGaps(f, account, categories)).ToArray(),
        .. d.Services.SelectMany(s => s.Families).Where(f => f.Readers.Any(r => r == service.Name))
            .SelectMany(f => ReaderGaps(f, account, categories)).ToArray()
    ];

    private static bool Can(Account account, string command, Family f, Access access, Category[] categories) =>
        Permissions.Allows(account, command, f.Prefix + "probe", access, categories);

    private static Finding[] OwnerGaps(Family f, Account account, Category[] categories)
    {
        Finding?[] found = [
            !Can(account, f.Type == "hash" ? "hset" : "set", f, Access.Write, categories)
                ? new("OwnerWriteDenied", f.Prefix) : null,
            !Can(account, f.Type == "hash" ? "hgetall" : "get", f, Access.Read, categories)
                ? new("OwnerReadDenied", f.Prefix) : null,
            f.Sliding && !SlidingRefresh().All(c => Can(account, c, f, Access.Write, categories))
                ? new("OwnerRefreshDenied", f.Prefix) : null
        ];
        return found.OfType<Finding>().ToArray();
    }

    private static Finding[] ReaderGaps(Family f, Account account, Category[] categories)
    {
        Finding?[] found = [
            !Can(account, f.Type == "hash" ? "hmget" : "get", f, Access.Read, categories)
                ? new("ReaderDenied", account.Name + " " + f.Prefix) : null,
            f.Sliding && !SlidingRefresh().All(c => Can(account, c, f, Access.Write, categories))
                ? new("SlidingRefreshDenied", account.Name + " " + f.Prefix) : null
        ];
        return found.OfType<Finding>().ToArray();
    }

    private static Finding[] Accounts(Declaration d, Snapshot s) => s.Accounts
        .Where(a => a.Enabled)
        .SelectMany(a => CheckAccount(d, s, a)).ToArray();

    private static Finding[] Password(Account account) =>
        account.NoPassword ? [new Finding("NoPassword", account.Name)] : [];

    private static Finding[] CheckAccount(Declaration d, Snapshot s, Account account)
    {
        if (d.Operators.Any(o => o == account.Name)) return Password(account);
        var service = d.Services.SingleOrDefault(x => x.Name == account.Name);
        if (service == null) return [new Finding("UndeclaredAccount", account.Name)];
        return [
            .. account.Selectors.SelectMany(x => Outside(d, service, x, s.Categories)).ToArray(),
            .. Keyless(account, Destructive(), "KeylessWrite", s.Categories),
            .. Keyless(account, Administrative(s.Categories), "AdministrativeCommand", s.Categories),
            .. account.Selectors.Any(x => !Permissions.Understood(x, s.Categories)) ? new Finding[0] : Missing(d, service, account, s.Categories),
            .. Password(account)
        ];
    }

    private static Finding[] MissingAccounts(Declaration d, Snapshot s) => d.Services
        .Where(x => !s.Accounts.Any(a => a.Name == x.Name && a.Enabled))
        .Select(x => new Finding("MissingAccount", x.Name)).ToArray();

    private static Finding[] Entries(Declaration d, Snapshot s) => s.Entries
        .SelectMany(e => CheckEntry(d, e)).ToArray();

    private static string Names(string[] fields) => string.Join("\n", fields.OrderBy(f => f, StringComparer.Ordinal));

    // The snapshot rounds the time left up to ten seconds, so the limit is rounded the same way.
    private static int Rounded(int seconds) => (seconds + 9) / 10 * 10;

    private static Finding[] CheckEntry(Declaration d, Entry e)
    {
        var family = d.Services.SelectMany(x => x.Families).SingleOrDefault(f => Under(e.Key, f.Prefix));
        if (family == null) return [];
        var comparable = e.Type == family.Type;
        Finding?[] found = [
            !comparable ? new("TypeMismatch", e.Key) : null,
            comparable && e.Format != family.Format ? new("FormatMismatch", e.Key) : null,
            comparable && e.Format == family.Format && Names(e.Fields) != Names(family.Fields)
                ? new("FieldMismatch", e.Key) : null,
            family.Expiry == Expiry.Required && e.Seconds == null && !e.FieldExpiry ? new("MissingExpiry", e.Key) : null,
            family.Expiry == Expiry.Required && e.Seconds > Rounded(family.MaxSeconds) ? new("ExpiryTooLong", e.Key) : null,
            family.Expiry == Expiry.Forbidden && (e.Seconds != null || e.SomeFieldsExpire)
                ? new("UnexpectedExpiry", e.Key) : null
        ];
        return found.OfType<Finding>().ToArray();
    }

    private static Finding[] Reviews(Declaration d, Snapshot s)
    {
        var accounts = s.Accounts.Where(a => a.Enabled && d.Services.Any(x => x.Name == a.Name)).ToArray();
        return [
            .. accounts.SelectMany(a => Keyless(a, Listing(), "KeyNamesVisible", s.Categories)).ToArray(),
            .. accounts.Where(a => a.Selectors.Any(x => !Permissions.Understood(x, s.Categories)))
                .Select(a => new Finding("UnsupportedRule", a.Name)).ToArray(),
            .. s.Entries.SelectMany(e => Unclear(d, e)).ToArray(),
            .. s.PopulatedDatabases.Where(n => !s.ScannedDatabases.Any(x => x == n))
                .Select(n => new Finding("UnscannedDatabase", "db" + n)).ToArray()
        ];
    }

    private static Finding[] Unclear(Declaration d, Entry e)
    {
        var owner = d.Services.SingleOrDefault(x => Under(e.Key, x.Prefix));
        var family = owner?.Families.SingleOrDefault(f => Under(e.Key, f.Prefix));
        Finding?[] found = [
            owner == null ? new("UnownedKey", e.Key) : family == null ? new("UndeclaredFamily", e.Key) : null,
            family?.Expiry == Expiry.Required && e.Seconds == null && e.FieldExpiry
                ? new("FieldExpiryOnly", e.Key) : null
        ];
        return found.OfType<Finding>().ToArray();
    }

    private static Finding[] Sort(Finding[] findings) => findings.Distinct()
        .OrderBy(f => f.Code, StringComparer.Ordinal).ThenBy(f => f.Subject, StringComparer.Ordinal).ToArray();

    public static Result Check(Declaration declared, Snapshot actual)
    {
        if (Invalid(declared)) return new(Verdict.CheckFailed, [], [new("InvalidDeclaration", "")]);
        if (Invalid(actual)) return new(Verdict.CheckFailed, [], [new("InvalidSnapshot", "")]);
        var violations = Sort([.. Accounts(declared, actual), .. MissingAccounts(declared, actual), .. Entries(declared, actual)]);
        var reviews = Sort(Reviews(declared, actual));
        return new(violations.Length > 0 ? Verdict.Block : reviews.Length > 0 ? Verdict.Review : Verdict.Pass,
            violations, reviews);
    }
}
