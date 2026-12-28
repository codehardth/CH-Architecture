namespace Resolution;

public enum Domain { Http, Messaging }
public enum Level { Pass, Review, Block, CheckFailed }

// An omitted dimension broadens a convention. Exception targets are complete
// identities. Prefix matching is only used during convention selection.
public sealed record Scope(Domain Domain, string? Service = null, string? Method = null, string? Path = null,
    string? Engine = null, string? Contract = null, string? Queue = null, string? Handler = null);

public sealed record Rule(string Id, Scope Scope, string Require);
public sealed record Approval(string Id, string Rule, Scope Target, string Allow, string Owner, string Reason,
    DateOnly Expires);
public sealed record Policy(Rule[] Conventions, Approval[] Exceptions);

public sealed record Finding(Level Level, string Code);
public sealed record Fact(Scope Target, string Pointer, Finding Default, string[] Required, string[] Alternatives,
    string? Mode = null, bool? InboxRow = null);
public sealed record Input(Fact[] Facts, Finding[] Issues);
public sealed record Decision(string Pointer, string[] Matching, string[] Selected, string? Expected,
    Finding BeforeException, Finding Result, string? Applied);
public sealed record Audit(string Id, string Status, Level Level);
public sealed record ResolutionReport(Level Level, Decision[] Decisions, Audit[] Exceptions, Finding[] Issues);
