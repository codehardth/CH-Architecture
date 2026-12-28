namespace Adapters;

public enum Engine { Wolverine, MassTransit }
public enum Processing { Inline, BufferedInMemory, Durable, Unknown }
public sealed record Route(string Contract, string Exchange);
public sealed record Listener(string Service, string Queue, string Contract, string Handler, bool Durable, Processing Mode);
public sealed record Receipt(string Service, string Queue, string Handler, string Contract);
public sealed record Target(string Queue, bool Durable);
public sealed record Observation(string Scenario, Engine Engine, string Publisher, Route[] Routes,
    Listener[] Listeners, Route Published, string RoutingKey, Target[] Destinations, Receipt[] Receipts, bool? InboxRow);
