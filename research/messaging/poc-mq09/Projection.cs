using Discovery;

public static class Projection
{
    private const string FileName = "research/messaging/poc-mq09/results/evidence.json";

    public static Snapshot RoundTrip(Traffic trace, int index, Trial trial)
    {
        var input = trace.Observation;
        var published = trial.Send.Select((s, i) => new Publisher(i + 1, s.Event, s.Service, s.Key));
        if (trace.Name != trial.Name || !published.SequenceEqual(input.Publications) ||
            trial.Install.Length != input.Bindings.Length || !trial.Install.ToHashSet().SetEquals(input.Bindings))
            throw new InvalidDataException($"Fixture diverged in {trace.Name}");

        // Reject incomplete capture before asking whether a listener is missing.
        var routed = input.Publications.SelectMany(p => input.Bindings.Where(b => Topic.Matches(b.Pattern, p.Key))
            .Select(b => (p.Number, b.Queue))).ToHashSet();
        if (input.Receipts.Length != routed.Count || !routed.SetEquals(input.Receipts.Select(r => (r.Number, r.Queue))))
            throw new InvalidDataException($"Incomplete routing evidence in {trace.Name}");

        var facts = Messaging.Collect(input, index).Select(f => f with
        {
            Origin = f.Origin with
            {
                File = FileName,
                Locator = "/samples/traces" + f.Origin.Locator.ToLowerInvariant()
            }
        }).ToArray();
        Provider[] providers = [Provider.Wolverine, Provider.RabbitMq];
        var graph = JsonWire.Normalize(new Graph(Model.Schema, "mq09-" + trace.Name, providers,
            providers.Select(p => new Source(p, Coverage.Complete)).ToArray(), facts));
        var back = JsonWire.Read<Graph>(JsonWire.Write(graph));
        if (JsonWire.Inspect(back).Quality != Quality.Complete)
            throw new InvalidDataException($"Incomplete graph in {trace.Name}");
        var observation = Messaging.Project(back);
        if (JsonWire.Write(observation) != JsonWire.Write(Messaging.Ordered(input)))
            throw new InvalidDataException($"Lost observations in {trace.Name}");
        return observation;
    }
}
