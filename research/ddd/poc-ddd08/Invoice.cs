namespace Billing;

public sealed record Invoice(int Id, int Period, int Amount, string Stage, int Revision);
public sealed record Command(string Key, string Action, int Id, int Amount);
public sealed record Decision(string Reason, Invoice? Save);

public static class Lifecycle
{
    public static Decision Apply(Invoice? current, Command command, int period)
    {
        if (current is null)
        {
            if (command.Action != "create") return new("missing", null);
            if (command.Id <= 0) return new("identity", null);
            return Rules.Price(new(command.Id, period, command.Amount, "draft", 1));
        }

        if (!Rules.CanReload(current)) return new("corrupt", null);
        if (current.Id != command.Id) return new("identity", null);

        var next = current with { Revision = current.Revision + 1 };
        return (current.Stage, command.Action) switch
        {
            ("draft", "edit") when current.Period != period => new("period", null),
            ("draft", "edit") => Rules.Price(next with { Amount = command.Amount }),
            ("draft", "issue") when current.Period == period => new("accepted", next with { Stage = "issued" }),
            ("issued", "close") => new("accepted", next with { Stage = "closed" }),
            _ => new("transition", null)
        };
    }
}
