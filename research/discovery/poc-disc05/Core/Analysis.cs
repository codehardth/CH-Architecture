namespace Adapters;

public enum Verdict { Pass, Block, Review, CheckFailed }
public sealed record Decision(Verdict Verdict, string[] Changes, string[] Gaps);

public static class Analysis
{
    private static bool Bad(string name) => string.IsNullOrWhiteSpace(name) ||
        name.Trim() != name || name.Any(char.IsControl);

    // One observed publication, one subscription per input queue and one
    // resolved exchange per contract. Reject ambiguous input rather than
    // joining it by array position or an unqualified class name.
    private static bool Invalid(Observation s) =>
        Bad(s.Scenario) || Bad(s.Publisher) || Bad(s.Published.Contract) || Bad(s.Published.Exchange) ||
        s.RoutingKey.Any(char.IsControl) ||
        s.Engine == Engine.MassTransit && (s.InboxRow != null || s.Listeners.Any(l => l != null && l.Mode != Processing.Unknown)) ||
        s.Routes.Any(r => r == null || Bad(r.Contract) || Bad(r.Exchange)) ||
        s.Listeners.Any(l => l == null || Bad(l.Contract) || Bad(l.Queue) || Bad(l.Service) || Bad(l.Handler)) ||
        s.Destinations.Any(q => q == null || Bad(q.Queue)) ||
        s.Receipts.Any(r => r == null || Bad(r.Contract) || Bad(r.Queue) || Bad(r.Service) || Bad(r.Handler)) ||
        s.Routes.Select(r => r.Contract).Distinct().Count() != s.Routes.Length ||
        s.Listeners.Select(l => l.Queue).Distinct().Count() != s.Listeners.Length ||
        s.Destinations.Select(q => q.Queue).Distinct().Count() != s.Destinations.Length;

    private static string[] Codes(string?[] codes) =>
        codes.OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();

    private static Decision Result(string[] changes, string[] gaps) =>
        new(changes.Length > 0 ? Verdict.Block : gaps.Length > 0 ? Verdict.Review : Verdict.Pass, changes, gaps);

    public static Decision Inspect(Observation s)
    {
        if (Invalid(s)) return new(Verdict.CheckFailed, [], ["InvalidEvidence"]);
        var active = s.Listeners.Where(l => l.Contract == s.Published.Contract).ToArray();
        var expected = active.Select(l => new Receipt(l.Service, l.Queue, l.Handler, l.Contract)).ToArray();
        var durable = active.Any(l => l.Mode == Processing.Durable);
        return Result(Codes([
            s.Routes.Any(r => r.Contract == s.Published.Contract && r.Exchange != s.Published.Exchange)
                ? "ExchangeMismatch" : null,
            active.Any(l => !s.Destinations.Any(d => d.Queue == l.Queue)) ? "UnreachableListener" : null,
            s.Destinations.Any(q => !active.Any(l => l.Queue == q.Queue)) ? "UnmatchedDestination" : null,
            active.Any(l => s.Destinations.Any(q => q.Queue == l.Queue && q.Durable != l.Durable))
                ? "QueueDurabilityMismatch" : null,
            expected.Any(r => !s.Receipts.Any(x => x == r)) ? "MissingReceipt" : null,
            s.Receipts.Any(r => !expected.Any(x => x == r)) ? "UnexpectedReceipt" : null,
            s.Receipts.Distinct().Count() != s.Receipts.Length ? "DuplicateReceipt" : null,
            durable && s.InboxRow == false ? "MissingInboxRow" : null,
            !durable && s.InboxRow == true && active.All(l => l.Mode != Processing.Unknown)
                ? "UnexpectedInboxRow" : null
        ]), Codes([
            !s.Routes.Any(r => r.Contract == s.Published.Contract) ? "UnknownRoute" : null,
            active.Length == 0 ? "NoListener" : null,
            s.Listeners.Any(l => l.Mode == Processing.Unknown) ? "UnknownProcessing" : null,
            durable && s.InboxRow == null ? "UnverifiedInbox" : null
        ]));
    }

    public static Decision Compare(Observation baseline, Observation candidate)
    {
        if (baseline.Engine != candidate.Engine || baseline.Published.Contract != candidate.Published.Contract)
            return new(Verdict.CheckFailed, [], ["ScopeMismatch"]);
        var a = Inspect(baseline);
        var b = Inspect(candidate);
        if (a.Verdict == Verdict.CheckFailed || b.Verdict == Verdict.CheckFailed)
            return new(Verdict.CheckFailed, [], ["InvalidEvidence"]);
        var original = baseline.Listeners;
        var current = candidate.Listeners;
        return Result(Codes([
            .. a.Changes, .. b.Changes,
            baseline.Publisher != candidate.Publisher ? "PublisherChanged" : null,
            baseline.Published.Exchange != candidate.Published.Exchange || baseline.RoutingKey != candidate.RoutingKey ||
                baseline.Routes.Any(r => candidate.Routes.Any(x => r.Contract == x.Contract && r.Exchange != x.Exchange))
                ? "RouteChanged" : null,
            original.Any(l => !current.Any(x => x.Queue == l.Queue)) ? "RemovedQueue" : null,
            current.Any(l => !original.Any(x => x.Queue == l.Queue)) ? "AddedQueue" : null,
            original.Any(l => current.Any(x => x.Queue == l.Queue &&
                (l.Service != x.Service || l.Handler != x.Handler || l.Contract != x.Contract))) ? "HandlerChanged" : null,
            original.Any(l => current.Any(x => x.Queue == l.Queue && x.Durable != l.Durable))
                ? "QueueDurabilityChanged" : null,
            original.Any(l => current.Any(x => x.Queue == l.Queue && x.Mode != l.Mode &&
                x.Mode != Processing.Unknown && l.Mode != Processing.Unknown)) ? "ProcessingChanged" : null
        ]), Codes([.. a.Gaps, .. b.Gaps,
            baseline.Routes.Any(r => !candidate.Routes.Any(x => x.Contract == r.Contract)) ||
            candidate.Routes.Any(r => !baseline.Routes.Any(x => x.Contract == r.Contract)) ? "RouteCoverage" : null]));
    }
}
