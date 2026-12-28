namespace Topology;

public sealed record Exchange(string Name, string Type, bool Durable, bool AutoDelete, bool? Internal);
public sealed record Queue(string Name, string? Type, bool Durable, bool AutoDelete, string? Dlx, string? Key);
public sealed record Binding(string Source, string DestinationType, string Destination, string Key);
public sealed record Policy(string Name, string Pattern, int Priority, string? Dlx, string? Key);
public sealed record Inventory(string Vhost, Exchange[] Exchanges, Queue[] Queues,
    Binding[] Bindings, Policy[] Policies, string[] Gaps);
public sealed record DeadLetter(string Queue, string? Policy, string? Exchange, string? Key);
public enum Verdict { Pass, Block, Review, CheckFailed }
public sealed record Result(Verdict Verdict, string[] Changes, string[] Issues);
