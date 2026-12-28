using Shop.Core;
using Shop.Infrastructure;

namespace Shop.Shell;

internal static class Program
{
    static string Execute(OrderEffect effect, Outbox sink) => effect switch
    {
        SaveOrder s => sink.Send(s.Id, $"save:{s.AmountInCents}"),
        RejectOrder r => sink.Send(r.Id, $"reject:{r.Reason}"),
        RequestReview q => sink.Send(q.Id, "review")
    };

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
            var retry = Orders.Decide(order);
            if (order != snapshot || !Equals(first.Value, retry.Value))
                throw new Exception("Unstable decision or modified input");
            if (Execute(first, sink) != expected || Execute(retry, sink) != expected)
                throw new Exception("Unexpected delivery");
        }
        if (sink.Count != cases.Length) throw new Exception("Duplicate delivery");
        Console.WriteLine($"orders={cases.Length} attempts={cases.Length * 2} writes={sink.Count}");
    }
}
