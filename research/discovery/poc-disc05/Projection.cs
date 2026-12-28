using Adapters;
using Discovery;
using System.Text.Json;

namespace Shop;

public static class Projection
{
    // DISC01 v1 has no MassTransit provider or messaging handler relation.
    // Project observed Wolverine traffic only. Keep both adapters in evidence.
    public static Graph Traffic(Observation[] samples)
    {
        var c = new Capture();
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = samples[i];
            if (sample.Engine != Engine.Wolverine) continue;
            if (Analysis.Inspect(sample).Verdict != Verdict.Pass)
                throw new InvalidDataException("Unverified route");
            var scope = sample.Scenario;
            Origin At(string path) => new(Provider.Wolverine,
                "research/discovery/poc-disc05/results/evidence.json", $"/{i}/{path}", Confidence.Observed);
            var pub = c.Node(Kind.Publication, scope, sample.Published.Contract, At("published"));
            c.Add(pub, Relation.PublishedBy, c.Node(Kind.Service, scope, sample.Publisher, At("publisher")), At("publisher"));
            c.Add(pub, Relation.Carries, c.Node(Kind.Message, scope, sample.Published.Contract, At("published/contract")),
                At("published/contract"));
            // Empty AMQP keys are meaningful. Use a JSON string literal for the non-empty graph name.
            c.Add(pub, Relation.RoutedAs, c.Node(Kind.RoutingKey, scope + "/" + sample.Published.Exchange,
                JsonSerializer.Serialize(sample.RoutingKey), At("routingKey")), At("routingKey"));
            for (var j = 0; j < sample.Receipts.Length; j++)
            {
                var copy = sample.Receipts[j];
                var at = At($"receipts/{j}");
                var delivery = c.Node(Kind.Delivery, scope, copy.Queue, at);
                c.Add(delivery, Relation.DeliveryOf, pub, at);
                c.Add(delivery, Relation.AtQueue, c.Node(Kind.Queue, scope, copy.Queue, at), at);
                c.Add(delivery, Relation.ConsumedBy, c.Node(Kind.Service, scope, copy.Service, at), at);
            }
        }
        return Wire.Normalize(new(Model.Schema, "disc05-wolverine-traffic", [Provider.Wolverine],
            [new(Provider.Wolverine, Coverage.Complete)], c.Facts));
    }
}
