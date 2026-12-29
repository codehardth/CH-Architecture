namespace Access;

public static class Isolation
{
    public static bool Matches(Caller caller, Target target) =>
        !string.IsNullOrWhiteSpace(caller.Tenant) && caller.Tenant == target.Tenant &&
        (target.DeclaredTenant == null || caller.Tenant == target.DeclaredTenant);
}
