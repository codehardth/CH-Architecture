using Discovery;
using Topology;

public static class Projection
{
    // DISC01 v1 has queue and topic-filter nodes but no exchange or policy nodes.
    public static Graph Topics(Inventory data)
    {
        if (Reconcile.Inspect(data).Verdict != Verdict.Pass) throw new InvalidDataException("Incomplete projection");
        var capture = new Capture();
        static Origin At(string pointer) => new(Provider.RabbitMq,
            "research/discovery/poc-disc04/results/inventory.json", pointer, Confidence.Observed);
        for (var i = 0; i < data.Queues.Length; i++)
            capture.Node(Kind.Queue, data.Vhost, data.Queues[i].Name, At($"/queues/{i}"));
        for (var i = 0; i < data.Bindings.Length; i++)
        {
            var b = data.Bindings[i];
            if (b.DestinationType != "queue" || !data.Exchanges.Any(e => e.Name == b.Source && e.Type == "topic")) continue;
            var at = At($"/bindings/{i}");
            var scope = $"{Uri.EscapeDataString(data.Vhost)}/{Uri.EscapeDataString(b.Source)}";
            var key = capture.Node(Kind.TopicFilter, scope, b.Key, at);
            capture.Add(new(Kind.Queue, data.Vhost, b.Destination), Relation.BoundTo, key, at);
        }
        return Wire.Normalize(new(Model.Schema, "disc04-topic-bindings", [Provider.RabbitMq],
            [new(Provider.RabbitMq, Coverage.Complete)], capture.Facts));
    }
}
