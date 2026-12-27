namespace Shop.Infrastructure;

// This demonstration never contacts a live service.
public sealed class Outbox
{
    readonly Dictionary<int, string> sent = [];
    public int Count => sent.Count;

    public string Send(int id, string message)
    {
        if (!sent.TryAdd(id, message) && sent[id] != message)
            throw new InvalidOperationException("Conflicting effect for the same ID");
        return sent[id];
    }
}
