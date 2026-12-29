using Policy;

namespace Lab;

public sealed record Case(string Name, string Caller, Invoice Resource, Conditions Environment, string Reason)
{
    public int Expected => Reason == "Allow" ? 200 : 403;
}

public static class Scenarios
{
    public static Case[] All()
    {
        var bill = new Invoice("requester", "north", "shipping", 10000, "THB", "Pending");
        var open = new Conditions(2, false);
        Case Test(string name, string reason, string who = "approver", Invoice? row = null, Conditions? env = null)
            => new(name, who, row ?? bill, env ?? open, reason);
        return [
            Test("exact-limit", "Allow"),
            Test("last-open-hour", "Allow", row: bill with { Amount = 1 }, env: new(9, false)),
            Test("over-limit", "Amount", row: bill with { Amount = 10001 }),
            Test("zero", "Amount", row: bill with { Amount = 0 }),
            Test("negative", "Amount", row: bill with { Amount = -1 }),
            Test("different-currency", "Currency", row: bill with { Currency = "USD" }),
            Test("owner", "SelfApproval", row: bill with { Owner = "approver" }),
            Test("other-tenant", "Tenant", "south"),
            Test("other-department", "Department", row: bill with { Department = "billing" }),
            Test("completed", "State", row: bill with { State = "Paid" }),
            Test("too-early", "Window", env: new(1, false)),
            Test("closing-time", "Window", env: new(10, false)),
            Test("freeze", "Window", env: new(5, true)),
            Test("unknown-time", "MissingEnvironment", env: new(null, false)),
            Test("unknown-freeze", "MissingEnvironment", env: new(2, null)),
            Test("no-department", "MissingSubject", "missing"),
            Test("malformed-limit", "MissingSubject", "invalid"),
            Test("missing-owner", "MissingResource", row: bill with { Owner = null }),
            Test("missing-amount", "MissingResource", row: bill with { Amount = null }),
            Test("missing-tenant", "MissingResource", row: bill with { Tenant = null }),
            Test("no-grant", "Permission", "writer")
        ];
    }
}
