using System.Collections.Immutable;
namespace Dp.Core;

// The caller supplies behaviour. Reading this code cannot settle the answer, so a person should look.
public static class Unknown
{
    public static int InjectedDelegate(ImmutableArray<int> xs, Func<int, int> f) => xs.Sum(f);
    public static int DeferredInput(IEnumerable<int> xs) => xs.Sum();
    public static int DeferredCast(System.Collections.IEnumerable xs) => xs.Cast<int>().Count();
    public static ImmutableArray<int> DeferredSpread(IEnumerable<int> xs) => [.. xs];
    public static ImmutableArray<int> InjectedComparer(ImmutableArray<int> xs, IComparer<int> c) => xs.OrderBy(x => x, c).ToImmutableArray();
    public static int OrderedInput(IOrderedEnumerable<int> xs) => xs.ThenBy(x => x).Count();
    public static string FormatObject(object o) => $"{o}";
    public static string FormatGeneric<T>(T value) => "v" + value;
    public static bool GenericEquality<T>(ImmutableArray<T> xs, T x) => xs.Contains(x);
    public static int WrappedDelegate(ImmutableArray<int> xs, Func<int, int> f) => xs.Sum(new Func<int, int>(f));
    public static int StoredLambda(ImmutableArray<int> xs, Func<int, int> g) { Func<int, int> f = x => x; f = g; return xs.Sum(f); }
    public static int ReassignedQuery(ImmutableArray<int> xs, IEnumerable<int> other) { var q = xs.Where(x => x > 0); q = other; return q.Sum(); }
    public static int InjectedGroup(IGrouping<string, int> g) => g.Sum();
    public static int InterfaceCount(IReadOnlyList<int> xs) => xs.Count;
    public static Exception AggregateInput(IEnumerable<Exception> errors) => new AggregateException(errors);
    public static int GenericGuard<T>(T value) where T : IComparable<T> { ArgumentOutOfRangeException.ThrowIfGreaterThan(value, value); return 1; }

    // The setter may be replaced or lives outside the analyzed source
    public static Contract VirtualSetter() => Contract.CreateOpen();
    public static Contract VirtualSetterInConstructor() => new("open", true);
    public static UriBuilder ExternalSetter() => new() { Port = 1 };
}
