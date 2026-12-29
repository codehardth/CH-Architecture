using Access;

namespace Study;

public static class Users
{
    public static readonly Trial[] Cases = [
        new("own read", "alice", "read", "north", 7, "Allowed"),
        new("own write", "alice", "write", "north", 7, "Allowed"),
        new("second owner", "bob", "write", "north", 8, "Allowed"),
        new("foreign read", "bob", "read", "north", 7, "Owner", Mutant: Guard.SkipOwner),
        new("foreign write", "alice", "write", "north", 8, "Owner", Mutant: Guard.SkipOwner),
        new("owner read only", "reader", "read", "north", 10, "Allowed"),
        new("owner lacks write", "reader", "write", "north", 10, "Permission"),
        new("no order", "alice", "read", "north", 99, "Missing"),
        new("unsigned", "absent", "write", "north", 7, "Unauthenticated"),
        new("user on service order", "alice", "write", "north", 9, "Owner")
    ];
}
