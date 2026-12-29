using Access;

namespace Study;

public sealed record Trial(string Name, string Who, string Action, string Tenant, int Id,
    string Expect, string? Declared = null, Guard Mutant = Guard.Full)
{
    public Target Target => new(Tenant, Id, Action, Declared);
}

public sealed record Run(string Study, Trial Trial, Guard Guard)
{
    public string Expected => Guard == Guard.Full ? Trial.Expect : "Allowed";
    public int Status => Expected switch
    {
        "Allowed" => 200, "Unauthenticated" => 401, "Missing" => 404, _ => 403
    };
}

public static class Plan
{
    public static Run[] All() =>
        new[] { ("05", Users.Cases), ("06", Tenants.Cases), ("07", Machines.Cases) }
            .SelectMany(x => x.Item2.SelectMany(t => t.Mutant == Guard.Full
                ? new[] { new Run(x.Item1, t, Guard.Full) }
                : [new Run(x.Item1, t, Guard.Full), new Run(x.Item1, t, t.Mutant)])).ToArray();
}
