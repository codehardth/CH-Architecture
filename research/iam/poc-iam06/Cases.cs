using Access;

namespace Study;

public static class Tenants
{
    // Both tenants contain order 7 for the same subject to isolate the tenant check.
    public static readonly Trial[] Cases = [
        new("consistent north", "alice", "read", "north", 7, "Allowed", "north"),
        new("consistent south", "cara", "write", "south", 8, "Allowed", "south"),
        new("same owner foreign read", "alice", "read", "south", 7, "Tenant", "south", Guard.SkipTenant),
        new("same owner foreign write", "alice", "write", "south", 7, "Tenant", "north", Guard.SkipTenant),
        new("message conflict", "alice", "write", "north", 7, "Tenant", "south", Guard.SkipTenant),
        new("no tenant claim", "unassigned", "read", "north", 11, "Tenant", null, Guard.SkipTenant),
        new("case mismatch", "alice", "read", "north", 7, "Tenant", "North", Guard.SkipTenant),
        new("empty assertion", "alice", "read", "north", 7, "Tenant", "", Guard.SkipTenant),
        new("foreign and unknown", "cara", "read", "north", 99, "Tenant"),
        new("own tenant foreign owner", "cara", "read", "south", 7, "Owner"),
        new("service crosses tenant", "inventory", "write", "south", 9, "Tenant", "south", Guard.SkipTenant)
    ];
}
