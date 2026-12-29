namespace Documents;

// A shape keeps field names and BSON types. Only the version number is kept as a value.
public sealed record Field(string Name, string Type);
public sealed record Shape(int? Version, Field[] Fields);
public sealed record Stored(Shape Shape, long Count);

public enum Unknown { Reject, Ignore, Keep }
// Needed means the application relies on the field. Enforced means the driver refuses a document without it.
// HasDefault means the class fills in a missing field. It does not replace a stored null.
public sealed record Expected(string Name, string[] Types, bool Needed, bool Enforced, bool HasDefault);
// What the driver writes when this reader loads a document of the first shape and saves all of it.
public sealed record Saved(Shape From, Shape To);
public sealed record Reader(string Name, Expected[] Fields, Unknown Unknown, bool SavesWhole, Saved[] Saves, string[] ServerNumbers);
public sealed record Writer(string Name, Shape Shape);
public sealed record Declaration(int[] Versions, Writer[] Writers, Reader[] Readers);

public sealed record Property(string Name, Schema Schema);
public sealed record Schema(string[] Types, string[] Required, Property[] Properties, bool Closed, int[] Values, Schema[] AnyOf);
public sealed record Validator(Schema? Schema, string Level, string Action, string[] Unsupported);
public sealed record Snapshot(Validator? Validator, Stored[] Stored, long Documents);

public enum Verdict { Pass, Block, Review, CheckFailed }
public sealed record Finding(string Code, string Subject);
public sealed record Result(Verdict Verdict, Finding[] Violations, Finding[] Reviews);
