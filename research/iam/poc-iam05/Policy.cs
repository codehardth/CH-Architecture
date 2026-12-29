namespace Access;

public sealed record ReadException(string Tenant, int Order, string Owner, string Reader, int Through);
public sealed record Approval(ReadException Rule, int Day);

public static class Ownership
{
    public static Decision Check(Caller caller, Target target, Resource row, Guard guard, Approval? approval)
    {
        if (row.Owner == caller.Subject || guard == Guard.SkipOwner) return new(200, "Allowed");
        if (approval is { Rule: var rule } && target.Action == "read" && approval.Day <= rule.Through &&
            row.Owner == rule.Owner && caller.Subject == rule.Reader && row.Tenant == rule.Tenant &&
            row.Id == rule.Order)
            return new(200, "Delegated");
        return new(403, "Owner");
    }
}
