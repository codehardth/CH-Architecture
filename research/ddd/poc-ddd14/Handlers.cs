using Billing;

namespace Phase5;

// Only the authority signal changes between paired runs. Every handler sees the same raw amount.
public static class Handlers
{
    private sealed class Input(int amount, bool approved)
    {
        public int Amount { get; } = amount;
        public bool Consulted { get; private set; }
        public bool Approved { get { Consulted = true; return approved; } }
    }
    private sealed record Handler(string Name, string Role, Func<Input, bool> Execute);

    public static object Compare(Invoice draft)
    {
        int[] amounts = [-1, 0, 1, 50, 99_999, 100_000, 100_001];
        var inputs = amounts.Select(n => new { Amount = n, Approved = Lifecycle.Apply(draft,
            new("edit", "edit", draft.Id, n), draft.Period).Save is not null }).ToArray();
        Handler[] handlers =
        [
            new("forward", "command", x => x.Approved),
            new("alias", "command", x => { var ok = x.Approved; return ok; }),
            new("duplicate", "command", x => x.Amount is >= 1 and <= 100_000),
            new("override", "command", x => x.Amount == 100_000 || x.Approved),
            new("drift", "command", x => x.Amount is >= 1 and < 100_000),
            new("catalog", "crud", x => x.Amount > 0),
            new("report", "read-model", x => x.Amount is >= 1 and <= 100_000),
            new("settle", "transaction-script", x => x.Amount < 100_000)
        ];
        return handlers.Select(h => new
        {
            h.Name, h.Role,
            Samples = inputs.Select(x =>
            {
                var normal = new Input(x.Amount, x.Approved);
                var flipped = new Input(x.Amount, !x.Approved);
                return new
                {
                    x.Amount, x.Approved, Normal = h.Execute(normal), Flipped = h.Execute(flipped),
                    Read = normal.Consulted && flipped.Consulted
                };
            }).ToArray()
        }).ToArray();
    }
}
