namespace Topology;

public static class Reconcile
{
    private static string[] Codes(string?[] values) =>
        values.OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();

    private static bool Invalid(Inventory t) =>
        t.Queues.Select(q => q.Name).Distinct().Count() != t.Queues.Length ||
        t.Exchanges.Select(e => e.Name).Distinct().Count() != t.Exchanges.Length ||
        t.Policies.Select(p => p.Name).Distinct().Count() != t.Policies.Length ||
        // Bindings may differ only by arguments, which the inventory reports as a gap.
        !t.Gaps.Any(g => g == "BindingArguments") && t.Bindings.Distinct().Count() != t.Bindings.Length ||
        t.Queues.Any(q => q.Key != null && q.Dlx == null);

    // RabbitMQ rejects dead-letter settings in operator policies, so they cannot change this route.
    private static bool UnknownPolicy(Inventory t, Queue q) =>
        t.Policies.Any(p => !Routing.Supported(p.Pattern)) ||
        t.Gaps.Any(g => g == "PolicyScope") ||
        Routing.Winners(t, q).Length > 1;

    private static bool MissingDestination(Inventory t, Binding b) => b.DestinationType == "queue"
        ? !t.Queues.Any(q => q.Name == b.Destination)
        : !t.Exchanges.Any(e => e.Name == b.Destination);

    private static bool BrokenDlx(Inventory t, Queue q)
    {
        var route = Routing.Effective(t, q);
        if (route.Exchange == null) return route.Key != null;
        if (route.Exchange == "") return route.Key != null && !t.Queues.Any(x => x.Name == route.Key);
        return !t.Exchanges.Any(e => e.Name == route.Exchange) ||
            (route.Key == null ? !Routing.ReachesQueue(t, route.Exchange)
                : Routing.Destinations(t, route.Exchange, route.Key).Length == 0);
    }

    public static Result Inspect(Inventory data)
    {
        if (Invalid(data)) return new(Verdict.CheckFailed, [], ["InvalidDefinition"]);
        string?[] issues = [
            .. data.Gaps,
            data.Queues.Length == 0 && data.Exchanges.Length == 0 ? "EmptyTopology" : null,
            data.Exchanges.Any(e => e.Internal == null) ? "UnknownInternal" : null,
            data.Exchanges.Any(e => e.Type is not ("direct" or "topic" or "fanout")) ? "ExchangeType" : null,
            data.Queues.Any(q => q.Type is not ("classic" or "quorum")) ? "QueueType" : null,
            data.Bindings.Any(b => !data.Exchanges.Any(e => e.Name == b.Source) || MissingDestination(data, b))
                ? "UnresolvedBinding" : null,
            data.Policies.Any(p => !Routing.Supported(p.Pattern)) ? "PolicyPattern" : null,
            data.Queues.Any(q => Routing.Winners(data, q).Length > 1) ? "PolicyTie" : null,
            data.Queues.Any(q => !UnknownPolicy(data, q) && BrokenDlx(data, q)) ? "UnresolvedDeadLetter" : null
        ];
        var codes = Codes(issues);
        return new(codes.Length == 0 ? Verdict.Pass : Verdict.Review, [], codes);
    }

    // One ambiguous queue cannot hide proven changes elsewhere. With an unknown
    // regular policy, an explicit queue argument still supplies that field.
    private static bool DifferentRoute(Inventory left, Queue a, Inventory right, Queue b)
    {
        var first = UnknownPolicy(left, a) ? null : Routing.Effective(left, a);
        var second = UnknownPolicy(right, b) ? null : Routing.Effective(right, b);
        var knownDlx = (first != null || a.Dlx != null) && (second != null || b.Dlx != null);
        var knownKey = (first != null || a.Key != null) && (second != null || b.Key != null);
        var before = first?.Exchange ?? a.Dlx;
        var after = second?.Exchange ?? b.Dlx;
        // A key has no effect until a dead-letter exchange is set.
        return knownDlx && before != after ||
            knownKey && (before ?? after) != null && (first?.Key ?? a.Key) != (second?.Key ?? b.Key);
    }

    public static Result Compare(Inventory declared, Inventory actual)
    {
        if (declared.Vhost != actual.Vhost) return new(Verdict.CheckFailed, [], ["ScopeMismatch"]);
        var left = Inspect(declared);
        var right = Inspect(actual);
        var issues = Codes([.. left.Issues, .. right.Issues]);
        if (left.Verdict == Verdict.CheckFailed || right.Verdict == Verdict.CheckFailed)
            return new(Verdict.CheckFailed, [], issues);

        string?[] changes = [
            declared.Exchanges.Any(e => !actual.Exchanges.Any(x => x.Name == e.Name)) ? "MissingExchange" : null,
            actual.Exchanges.Any(e => !declared.Exchanges.Any(x => x.Name == e.Name)) ? "ExtraExchange" : null,
            declared.Exchanges.Any(e => actual.Exchanges.Any(x => x.Name == e.Name &&
                (x.Type != e.Type || x.Durable != e.Durable || x.AutoDelete != e.AutoDelete ||
                 x.Internal != null && e.Internal != null && x.Internal != e.Internal))) ? "ExchangeChanged" : null,
            declared.Queues.Any(q => !actual.Queues.Any(x => x.Name == q.Name)) ? "MissingQueue" : null,
            actual.Queues.Any(q => !declared.Queues.Any(x => x.Name == q.Name)) ? "ExtraQueue" : null,
            declared.Queues.Any(q => actual.Queues.Any(x => x.Name == q.Name &&
                (x.Durable != q.Durable || x.AutoDelete != q.AutoDelete ||
                 x.Type != null && q.Type != null && x.Type != q.Type))) ? "QueueChanged" : null,
            declared.Bindings.Any(b => !actual.Bindings.Any(x => x == b)) ? "MissingBinding" : null,
            actual.Bindings.Any(b => !declared.Bindings.Any(x => x == b)) ? "ExtraBinding" : null,
            declared.Queues.Any(q => actual.Queues.Any(x => x.Name == q.Name &&
                DifferentRoute(declared, q, actual, x))) ? "DeadLetterChanged" : null
        ];
        var diff = Codes(changes);
        return new(diff.Length > 0 ? Verdict.Block : issues.Length > 0 ? Verdict.Review : Verdict.Pass, diff, issues);
    }
}
