public enum Listener { Inline, Durable, Buffered }
public enum Boundary { BeforeCommit, AfterCommit, ClaimOnly }
public enum Guard { None, Envelope, Operation }
public enum Delivery { Original, FollowUp, Reissued }
public sealed record Reserve(int Slot, int Order, int Units);

public sealed record Scenario(int Slot, Listener Listener, Boundary Boundary, Guard Guard)
{
    public string Queue(string schema) => $"{schema}_{Slot}";
    public Guid Id(Delivery delivery) => new(Slot, (short)((int)delivery + 1), 0, new byte[8]);
    public Reserve Body(Delivery delivery) => delivery == Delivery.FollowUp
        ? new(Slot, Slot * 10 + 1, 3) : new(Slot, Slot * 10, 2);

    public static Scenario[] All()
    {
        var cases = new List<Scenario>();
        foreach (var listener in Enum.GetValues<Listener>())
        foreach (var boundary in Enum.GetValues<Boundary>())
        foreach (var guard in Enum.GetValues<Guard>())
        {
            if (boundary == Boundary.ClaimOnly && guard != Guard.Operation) continue;
            cases.Add(new(cases.Count + 1, listener, boundary, guard));
        }
        return cases.ToArray();
    }
}
