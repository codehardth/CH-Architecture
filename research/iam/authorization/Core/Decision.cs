namespace Access;

public enum Guard { Full, SkipOwner, SkipTenant, SkipClient, SkipScope, SkipOperation }
public sealed record Caller(string Subject, string Client, string? Tenant, bool Read, bool Write, bool Dispatch);
public sealed record Target(string Tenant, int Id, string Action, string? DeclaredTenant);
public sealed record Resource(string Tenant, int Id, string Owner);
public sealed record Decision(int Status, string Reason);

public static class Gate
{
    public static Decision? Denial(Caller? caller, Target request, Guard guard)
    {
        if (caller == null || string.IsNullOrWhiteSpace(caller.Subject)) return new(401, "Unauthenticated");
        if (request.Action switch { "read" => !caller.Read, "write" => !caller.Write, _ => true })
            return new(403, "Permission");
        if (guard != Guard.SkipTenant && !Isolation.Matches(caller, request))
            return new(403, "Tenant");
        return null;
    }

    public static Decision Check(Caller? caller, Target request, Resource? row, Guard guard, Approval? approval = null)
    {
        var denial = Denial(caller, request, guard);
        if (denial != null) return denial;
        if (row == null || row.Id != request.Id || row.Tenant != request.Tenant)
            return new(404, "Missing");
        if (caller!.Client == "portal")
            return Ownership.Check(caller, request, row, guard, approval);
        return Services.Check(caller, request, row, guard);
    }
}
