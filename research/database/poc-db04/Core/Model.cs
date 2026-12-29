namespace KeySpace;

public enum Expiry { Required, Forbidden }
public sealed record Family(string Prefix, string Type, string Format, string[] Fields, Expiry Expiry,
    int MaxSeconds, bool Sliding, string[] Readers);
public sealed record Service(string Name, string Prefix, Family[] Families);
public sealed record Declaration(string[] Operators, Service[] Services);

public sealed record KeyRule(string Pattern, bool Read, bool Write);
// Redis evaluates the root permissions and each selector on their own. A command never combines two of them.
public sealed record Selector(string[] Commands, KeyRule[] Keys);
public sealed record Account(string Name, bool Enabled, bool NoPassword, Selector[] Selectors);
public sealed record Category(string Name, string[] Commands);
// Seconds is null when the key never expires. The format keeps field names and drops every value.
// FieldExpiry means that every hash field expires, and SomeFieldsExpire that at least one does.
public sealed record Entry(int Database, string Key, string Type, string Format, string[] Fields, int? Seconds,
    bool FieldExpiry, bool SomeFieldsExpire);
public sealed record Snapshot(Account[] Accounts, Category[] Categories, Entry[] Entries, int[] ScannedDatabases,
    int[] PopulatedDatabases);

public enum Verdict { Pass, Block, Review, CheckFailed }
public sealed record Finding(string Code, string Subject);
public sealed record Result(Verdict Verdict, Finding[] Violations, Finding[] Reviews);
