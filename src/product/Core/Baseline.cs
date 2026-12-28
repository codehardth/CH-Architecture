using System.Collections.Immutable;

namespace Architecture.Policy;

public sealed record Occurrences(int Previous, int Current);
public sealed record Difference(int Existing, int Added, int Resolved);
public sealed record Comparison(Difference Total, bool MayUpdate);

public static partial class Engine
{
    // One pair per distinct identity. A second occurrence cannot reuse the first one's allowance.
    public static Difference Compare(Occurrences counts)
    {
        var existing = counts.Previous < counts.Current ? counts.Previous : counts.Current;
        return new(existing, counts.Current - existing, counts.Previous - existing);
    }

    public static Comparison CompareBaseline(ImmutableArray<Occurrences> counts, bool acceptNew)
    {
        var existing = 0;
        var added = 0;
        var resolved = 0;
        foreach (var count in counts)
        {
            var delta = Compare(count);
            existing += delta.Existing;
            added += delta.Added;
            resolved += delta.Resolved;
        }
        return new(new(existing, added, resolved), acceptNew || added == 0);
    }
}
