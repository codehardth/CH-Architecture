namespace Access;

public static class Services
{
    // Test contract. Delegated user access and service-owned work are disjoint.
    public static Decision Check(Caller caller, Target request, Resource row, Guard guard)
    {
        if (guard != Guard.SkipClient && caller.Client is not ("inventory" or "no-scope" or "limited"))
            return new(403, "Client");
        if (!caller.Dispatch && guard != Guard.SkipScope) return new(403, "Scope");
        if (row.Owner != "service:inventory") return new(403, "ServiceResource");
        if (request.Action != "write" && guard != Guard.SkipOperation) return new(403, "Operation");
        return new(200, "Allowed");
    }
}
