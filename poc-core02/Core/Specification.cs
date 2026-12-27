namespace Architecture.Specification;

// Closed v1 profiles. Fixed requirements (such as purity) cannot be disabled on a bound model.
public enum Layer { Core, Infrastructure, Shell }
[Flags]
public enum Edges { None = 0, Core = 1, Infrastructure = 2, Shell = 4 }
public enum Immutability { Enforced, Unchecked }
public enum Matching { Required, Optional }
public enum Representation { Data, Unchecked }
public enum Unresolved { Review, Block }
public enum Direction { Send, Receive }

public sealed record Project(string ProjectPath, string Assembly, string Namespace, Edges Allowed, Edges Expected);
public sealed record UnionRules(Matching ExhaustiveMatching, bool AllowDiscardPattern,
    bool AllowInfrastructureCases, bool AllowMutableState);
public sealed record Effects(string EntryPoint, string Union, Representation Representation);
public sealed record FcisV1(Project Core, Project Infrastructure, Project Shell, Immutability Immutability,
    UnionRules Unions, Effects Effects, Unresolved Unresolved);

public sealed record Backend(string Root, string Policy);
public sealed record Frontend(string Source, string Policy);
public sealed record Database(string Source, string Policy, Layer Layer);
public sealed record Rest(string Candidate, string Response);
public sealed record Grpc(string Baseline, string Candidate, string Policy);
public sealed record StreamCheck(string Contract, string Capture, string Address, Direction Action);
public sealed record GateV1(Backend Backend, Frontend Frontend, Database Database, Rest Rest,
    Grpc Grpc, StreamCheck Sse, StreamCheck Ws);
