using Access;

namespace Study;

public static class Machines
{
    public static readonly Trial[] Cases = [
        new("authorized service", "inventory", "write", "north", 9, "Allowed"),
        new("unlisted client", "reporter", "write", "north", 9, "Client", Mutant: Guard.SkipClient),
        new("absent scope", "no-scope", "write", "north", 9, "Scope", Mutant: Guard.SkipScope),
        new("read outside contract", "inventory", "read", "north", 9, "Operation", Mutant: Guard.SkipOperation),
        new("read role only", "limited", "write", "north", 9, "Permission"),
        new("wrong audience", "other-api", "write", "north", 9, "Unauthenticated"),
        new("personal order", "inventory", "write", "north", 7, "ServiceResource"),
        new("empty credentials", "absent", "write", "north", 9, "Unauthenticated")
    ];
}
