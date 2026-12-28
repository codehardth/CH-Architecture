using RabbitMQ.Client;

public sealed class Experiment(IChannel channel, Broker broker, Services services, string prefix,
    string exchange, string tap, Dictionary<string, string> listeners)
{
    public async Task<Snapshot> Run(Case scenario)
    {
        foreach (var binding in scenario.Install)
            await channel.QueueBindAsync(prefix + binding.Queue, exchange, binding.Pattern);
        try
        {
            var bindings = await broker.Bindings();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var observed = await Capture(scenario.Send, bindings, limit.Token);
            var after = await broker.Bindings();
            if (!bindings.SequenceEqual(after))
                throw new InvalidOperationException("Bindings changed during observation");
            return observed;
        }
        finally
        {
            foreach (var binding in scenario.Install)
                await channel.QueueUnbindAsync(prefix + binding.Queue, exchange, binding.Pattern);
        }
    }

    private async Task<Snapshot> Capture(Send[] sends, Binding[] bindings, CancellationToken token)
    {
        var messages = new Dictionary<Guid, (Wire Copy, int Number)>();
        var published = new List<Publisher>();
        foreach (var send in sends)
        {
            var body = new Signal(Guid.NewGuid(), send.Event);
            await services.Send(send, body);
            var wire = await broker.Publication(token);
            if (wire.Body != body || wire.Source != send.Service || wire.RoutingKey != send.Key)
                throw new InvalidOperationException("Publication differs from the injected stimulus");
            var number = messages.Count + 1;
            messages.Add(wire.MessageId, (wire, number));
            published.Add(new Publisher(number, wire.Body.Event, wire.Source, wire.RoutingKey));
        }

        // A unique marker on each single-consumer queue bounds this batch without a quiet-period sleep.
        var fences = listeners.Keys.ToDictionary(queue => queue, _ => Guid.NewGuid());
        foreach (var (queue, id) in fences) await broker.Fence(queue, id, token);
        var receipts = new List<Receipt>();
        while (fences.Count > 0)
        {
            var arrival = await services.Next(token);
            var queue = broker.LocalName(arrival.Queue);
            if (!fences.TryGetValue(queue, out var fence) || listeners[queue] != arrival.Service)
                throw new InvalidOperationException("Unexpected listener or late receipt");
            if (arrival.MessageId == fence && arrival.Body == new Signal(fence, "Fence"))
            {
                fences.Remove(queue);
                continue;
            }
            if (!messages.TryGetValue(arrival.MessageId, out var sent) ||
                sent.Copy.Body != arrival.Body || sent.Copy.Source != arrival.Source)
                throw new InvalidOperationException("Handler did not receive the witnessed message");
            receipts.Add(new Receipt(sent.Number, queue, arrival.Service));
        }

        // A bound queue can hold a message without a service ever receiving it.
        foreach (var retained in await broker.Retained("pending", token))
        {
            if (!messages.TryGetValue(retained.MessageId, out var seen) || seen.Copy != retained)
                throw new InvalidOperationException("Unattributed message in idle queue");
            receipts.Add(new Receipt(seen.Number, "pending", null));
        }
        foreach (var queue in listeners.Keys.Append("pending").Append(broker.LocalName(tap)))
        {
            var state = await channel.QueueDeclarePassiveAsync(prefix + queue, token);
            if (state.ConsumerCount != (listeners.ContainsKey(queue) ? 1 : 0) || state.MessageCount != 0)
                throw new InvalidOperationException($"Unexpected consumers or backlog on {queue}");
        }
        return new Snapshot(published.ToArray(), bindings, receipts.OrderBy(x => x.Number)
            .ThenBy(x => x.Queue, StringComparer.Ordinal).ToArray());
    }
}
