using Shop.Core;

namespace Shop.Shell;

// One in-memory sink, keyed by immutable order ID. No real storage or notifications.
internal sealed class Outbox
{
    readonly Dictionary<int, string> sent = [];
    public int Count => sent.Count;
    public int Attempts { get; private set; }

    public string Execute(OrderEffect effect) => effect switch
    {
        SaveOrder s => Send(s.Id, $"save:{s.AmountInCents}"),
        RejectOrder r => Send(r.Id, $"reject:{r.Reason}"),
        RequestReview q => Send(q.Id, "review")
    };

    string Send(int id, string message)
    {
        Attempts++;
        if (!sent.TryAdd(id, message) && sent[id] != message)
            throw new InvalidOperationException("Conflicting effect for the same ID");
        return sent[id];
    }
}

internal static class Program
{
    static void Main()
    {
        var sink = new Outbox();
        (long Amount, string Expected)[] cases = [
            (-1, "reject:Invalid amount"), (0, "reject:Invalid amount"),
            (1, "save:1"), (100_000, "save:100000"), (100_001, "review")
        ];
        foreach (var (amount, expected) in cases)
        {
            var order = new Order(sink.Count + 1, amount);
            var snapshot = order with { };
            var first = Orders.Decide(order);
            var replay = Orders.Decide(order);
            if (order != snapshot || !Equals(first.Value, replay.Value))
                throw new Exception("Input changed or decision varied");
            if (sink.Execute(first) != expected || sink.Execute(replay) != expected)
                throw new Exception($"Wrong route for {amount}");
        }
        if (sink.Count != cases.Length || sink.Attempts != 2 * cases.Length)
            throw new Exception("Retry duplicated a write");
        Console.WriteLine($"orders={cases.Length} attempts={sink.Attempts} writes={sink.Count}");
    }
}
