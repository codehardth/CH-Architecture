using Vogen;

namespace Billing;

[ValueObject<int>]
public readonly partial struct GeneratedId
{
    private static Validation Validate(int value) => value > 0 ? Validation.Ok : Validation.Invalid("positive ID");
}

public sealed record ManualId
{
    public int Value { get; }
    private ManualId(int value) => Value = value;
    public static ManualId From(int value) =>
        value > 0 ? new(value) : throw new ArgumentOutOfRangeException(nameof(value));
}

// Compare a defensive deep copy with an outer read-only wrapper over the same mutable rows.
public sealed class Lines(int[][] input, bool copy) : IEquatable<Lines>
{
    private readonly IReadOnlyList<int[]> rows = Array.AsReadOnly(
        copy ? input.Select(row => row.ToArray()).ToArray() : input);

    public bool Equals(Lines? other) => other is not null && rows.Count == other.rows.Count &&
        rows.Zip(other.rows).All(pair => pair.First.SequenceEqual(pair.Second));
    public override bool Equals(object? obj) => Equals(obj as Lines);
    public override int GetHashCode() => rows.SelectMany(row => row).Aggregate(17, (hash, n) => hash * 31 + n);
}

public static class Values
{
    private static object Check<T>(Func<int, T> from, Func<T, int> read) where T : notnull
    {
        var id = from(41);
        var same = from(41);
        var keys = new HashSet<T> { id, same, from(42) };
        return new
        {
            Accepted = new[] { -1, 0, 1, 41 }.Where(n =>
            {
                try
                {
                    if (read(from(n)) != n) throw new InvalidOperationException("ID changed");
                    return true;
                }
                catch (ArgumentOutOfRangeException) when (typeof(T) == typeof(ManualId)) { return false; }
                catch (ValueObjectValidationException) when (typeof(T) == typeof(GeneratedId)) { return false; }
            }).ToArray(),
            Equal = id.Equals(same), SameHash = id.GetHashCode() == same.GetHashCode(),
            Distinct = !id.Equals(from(42)), Keys = keys.Count
        };
    }

    public static object Probe()
    {
        int[][] source = [[1, 5], [2, 10]];
        var frozen = new Lines(source, true);
        var aliased = new Lines(source, false);
        var reference = new Lines([[1, 5], [2, 10]], true);
        var before = new HashSet<Lines> { frozen, reference, aliased };
        source[0][1]++;
        return new
        {
            Handwritten = Check(ManualId.From, id => id.Value),
            Generated = Check(GeneratedId.From, id => id.Value),
            // The consumer skipped the factory. Read the uninitialized value to test its guard.
            UseSite = Uninitialized(),
            BeforeKeys = before.Count, CopyStable = frozen.Equals(reference) &&
                frozen.GetHashCode() == reference.GetHashCode(),
            AliasChanged = !aliased.Equals(reference) && aliased.GetHashCode() != reference.GetHashCode()
        };
    }

    private static string Uninitialized()
    {
        try { _ = (new GeneratedId[1])[0].Value; return "unguarded"; }
        catch (ValueObjectValidationException) { return "rejected"; }
    }
}
