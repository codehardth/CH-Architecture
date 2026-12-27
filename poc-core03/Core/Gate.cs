using System.Collections.Immutable;
using Architecture.Specification;

namespace Architecture.Policy;

public sealed record Check(string Slot, string Status, int Exit);

public static partial class Engine
{
    // The seven required slots are fixed by the version 1 profile.
    public static Decision Decide(GateV1 spec, ImmutableArray<Check> checks)
    {
        if (spec is not { Backend: not null, Frontend: not null, Database: not null,
                Rest: not null, Grpc: not null, Sse: not null, Ws: not null })
            return new CheckFailed("gate", "missing-configuration");
        if (checks.IsDefault || checks.Length != 7)
            return new CheckFailed("gate", "expected-seven-checks");

        Decision result = new Pass();
        for (var i = 0; i < checks.Length; i++)
        {
            string slot = i switch
            {
                0 => "backend", 1 => "frontend", 2 => "database", 3 => "rest",
                4 => "grpc", 5 => "sse", 6 => "ws", _ => ""
            };
            var check = checks[i];
            if (check is null || check.Slot != slot)
                return Stronger(result, new CheckFailed(slot, "missing-or-misordered"));
            Decision current = (check.Status, check.Exit) switch
            {
                ("pass", 0) => new Pass(),
                ("review", 3) => new Review(slot, "unresolved"),
                ("block", 1) => new Block(slot, "violation"),
                ("check-failed", 2) => new CheckFailed(slot, "analyzer-failed"),
                _ => new CheckFailed(slot, "invalid-status-or-exit")
            };
            result = Stronger(result, current);
        }
        return result;
    }
}
