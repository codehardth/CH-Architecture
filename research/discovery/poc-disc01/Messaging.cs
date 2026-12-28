using Discovery;
using System.Globalization;
using System.Text.Json;

public sealed record Example(string Name, Contract[] Contracts, Snapshot Observation, Decision Decision);

public static class Messaging
{
    public const string FileName = "research/messaging/poc-mq06/results/evidence.json";

    public static Fact[] Collect(Snapshot input, int index)
    {
        Origin At(Provider provider, string item) => new(provider, FileName,
            $"/{index}/Observation/{item}", Confidence.Observed);
        // A delivery is identified by publication number and queue. A second receipt of the same
        // publication on one queue would collapse into the first, so refuse it.
        if (input.Receipts.DistinctBy(r => (r.Number, r.Queue)).Count() != input.Receipts.Length)
            throw new InvalidDataException("RepeatedReceipt");
        var graph = new Capture();
        for (var i = 0; i < input.Publications.Length; i++)
        {
            var p = input.Publications[i];
            var at = At(Provider.Wolverine, $"Publications/{i}");
            var publication = graph.Node(Kind.Publication, "mq06", p.Number.ToString(CultureInfo.InvariantCulture), at);
            graph.Add(publication, Relation.PublishedBy, graph.Node(Kind.Service, "demo", p.Service, at), at);
            graph.Add(publication, Relation.Carries, graph.Node(Kind.Message, "mq06", p.Event, at), at);
            graph.Add(publication, Relation.RoutedAs, graph.Node(Kind.RoutingKey, "mq06", p.Key, at), at);
        }
        for (var i = 0; i < input.Bindings.Length; i++)
        {
            var b = input.Bindings[i];
            var at = At(Provider.RabbitMq, $"Bindings/{i}");
            graph.Add(graph.Node(Kind.Queue, "mq06", b.Queue, at), Relation.BoundTo,
                graph.Node(Kind.TopicFilter, "mq06", b.Pattern, at), at);
        }
        for (var i = 0; i < input.Receipts.Length; i++)
        {
            var receipt = input.Receipts[i];
            var at = At(receipt.Service == null ? Provider.RabbitMq : Provider.Wolverine, $"Receipts/{i}");
            var number = receipt.Number.ToString(CultureInfo.InvariantCulture);
            // The same publication on different queues gives different deliveries.
            var delivery = graph.Node(Kind.Delivery, number, receipt.Queue, at);
            graph.Add(delivery, Relation.DeliveryOf, new(Kind.Publication, "mq06", number), at);
            graph.Add(delivery, Relation.AtQueue, graph.Node(Kind.Queue, "mq06", receipt.Queue, at), at);
            if (receipt.Service == null)
                graph.Add(delivery, Relation.Retained, null, at);
            else
                graph.Add(delivery, Relation.ConsumedBy, graph.Node(Kind.Service, "demo", receipt.Service, at), at);
        }
        return graph.Facts;
    }

    // Rebuild observations from graph values only. Neither the contract nor the original snapshot
    // is available to this projection. Provenance remains a locator, never a data source.
    public static Snapshot Project(Graph graph)
    {
        var facts = graph.Facts;
        Entity[] Nodes(Kind kind) => facts.Where(f => f.Relation == Relation.Exists && f.Subject.Kind == kind)
            .Select(f => f.Subject).Distinct().ToArray();
        string Target(Entity node, Relation type) => facts.Where(f => f.Subject == node && f.Relation == type)
            .Select(f => f.Target!.Name).Distinct(StringComparer.Ordinal).Single();
        static int Number(string text) => int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        var sent = Nodes(Kind.Publication).Select(p => new Publisher(Number(p.Name),
            Target(p, Relation.Carries), Target(p, Relation.PublishedBy), Target(p, Relation.RoutedAs)));
        var bindings = facts.Where(f => f.Relation == Relation.BoundTo)
            .Select(b => new Binding(b.Subject.Name, b.Target!.Name)).Distinct();
        var receipts = Nodes(Kind.Delivery).Select(d => new Receipt(Number(Target(d, Relation.DeliveryOf)),
            Target(d, Relation.AtQueue), facts.Any(f => f.Subject == d && f.Relation == Relation.Retained)
                ? null : Target(d, Relation.ConsumedBy)));
        return Ordered(new(sent.ToArray(), bindings.ToArray(), receipts.ToArray()));
    }

    public static Snapshot Ordered(Snapshot snapshot) => new(
        snapshot.Publications.OrderBy(p => p.Number).ToArray(),
        snapshot.Bindings.OrderBy(b => b.Queue, StringComparer.Ordinal).ThenBy(b => b.Pattern, StringComparer.Ordinal).ToArray(),
        snapshot.Receipts.OrderBy(r => r.Number).ThenBy(r => r.Queue, StringComparer.Ordinal)
            .ThenBy(r => r.Service, StringComparer.Ordinal).ToArray());

    public static void Verify(Example sample, Graph graph)
    {
        var restored = Project(graph);
        if (JsonSerializer.Serialize(Ordered(sample.Observation)) != JsonSerializer.Serialize(restored))
            throw new InvalidOperationException($"Lost observations in {sample.Name}");
        var replay = Policy.Evaluate(sample.Contracts, restored);
        if (JsonSerializer.Serialize(replay) != JsonSerializer.Serialize(sample.Decision))
            throw new InvalidOperationException($"Changed MQ06 findings, edges or cycles in {sample.Name}");
    }
}
