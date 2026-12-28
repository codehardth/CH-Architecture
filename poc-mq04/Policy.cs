// Policy evaluation only consumes facts. It has no dependency on Wolverine or PostgreSQL.
public static class Policy
{
    public static Violation Evaluate(Scenario test, Reservation[] effects, int conflicts)
    {
        var correct = SameRows(test.Expected, effects);
        if (correct && conflicts == test.Conflicts) return Violation.None;
        if (correct && test.Conflicts == 1 && conflicts == 0) return Violation.MissingConflict;
        if (test.Expected is [var one] && effects is [var a, var b]
            && a == one && b == one && conflicts == test.Conflicts)
            return Violation.DuplicateEffect;

        // A lost reservation or a wrong quantity cannot satisfy a negative control.
        throw new InvalidOperationException($"Unexpected effect or conflict for {test.Guard} / {test.Name}");
    }

    public static bool SameRows(Reservation[] expected, Reservation[] actual) =>
        expected.Length == actual.Length && Sort(expected).SequenceEqual(Sort(actual));

    public static Reservation[] Sort(IEnumerable<Reservation> rows) => rows
        .OrderBy(r => r.Consumer, StringComparer.Ordinal)
        .ThenBy(r => r.Tenant, StringComparer.Ordinal)
        .ThenBy(r => r.Operation, StringComparer.Ordinal)
        .ThenBy(r => r.Units).ToArray();
}
