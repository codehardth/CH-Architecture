using System.Collections.Immutable;
using System.Globalization;
namespace Dp.Core;

// Each result depends on something other than the arguments, or changes something outside. None may pass.
public static class Effects
{
    static int Clock(int x) => DateTime.UtcNow.Second + x;

    // Calls the compiler writes for you
    public static int UsingDispose() { using var p = new Probe(); return 1; }
    public static int UsingBlock() { using (new Probe()) return 1; }
    public static int DisposeInput(Stream s) { using (s) return 1; }
    public static string ImplicitToString(Stamp s) => $"{s}";
    public static string ConcatToString(Stamp s) => "at " + s;
    public static string AppendToString(Stamp s) { var t = ""; t += s; return t; }
    public static string PinnedToString(Stamp s) => string.Create(CultureInfo.InvariantCulture, $"{s}");
    public static int Deconstructs(Pair p) { var (a, _) = p; return a; }
    public static int DeconstructLoop(Pair[] ps) { var n = 0; foreach (var (a, _) in ps) n += a; return n; }
    public static bool PositionalPattern(Pair p) => p is (1, _);
    public static Copied CopyConstructor(Copied c) => c with { };
    public static int IndexFromEnd(Shelf s) => s[^1];
    public static bool ListPattern(Shelf s) => s is [1];
    public static string FormatRecord(Bid b) => $"{b}";
    public static int MutablePrimaryParameter(Counter c) => c.Next();

    // Culture and time zone
    public static string CultureInterpolation(double d) => $"{d}";
    public static string CultureConcat(double d) => "THB " + d;
    public static string CultureAppend(double d) { var t = ""; t += d; return t; }
    public static string GroupSeparator(int n) => $"{n:N0}";
    public static string NullProvider(double d) => d.ToString((IFormatProvider?)null);
    public static string CurrentCulture(double d) => d.ToString(CultureInfo.CurrentCulture);
    public static DateTime LocalTime(DateTime d) => d.ToLocalTime();
    public static DateTime ParseLocal(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture);
    public static string OffsetFormat(DateTime d) => d.ToString("zzz", CultureInfo.InvariantCulture);
    public static ImmutableArray<Vendor> CultureOrder(ImmutableArray<Vendor> v) => v.OrderBy(x => x.Name).ToImmutableArray();
    public static ImmutableSortedSet<string> CultureSortedSet(ImmutableArray<string> v) => ImmutableSortedSet.CreateRange(v);

    // Behind a standard library call
    public static int LambdaClock(ImmutableArray<int> xs) => xs.Sum(x => x + DateTime.UtcNow.Second);
    public static int LambdaHelper(ImmutableArray<int> xs) => xs.Sum(x => Clock(x));
    public static int MethodGroup(ImmutableArray<int> xs) => xs.Sum(Clock);
    public static int LambdaWrite(ImmutableArray<int> xs, int[] acc) => xs.Sum(x => acc[0] += x);
    public static void CopyOut(ImmutableArray<int> xs, int[] target) => xs.CopyTo(target);
    public static bool CustomContains(ImmutableArray<Eq> xs, Eq e) => xs.Contains(e);
    public static bool CustomEquality(Holder a, Holder b) => a == b;
    public static bool InheritedEquality(Derived a, Derived b) => a == b;
    public static int CustomKey(ImmutableDictionary<Eq, int> map, Eq key) => map[key];
    public static int CustomDistinct(ImmutableArray<Holder> xs) => xs.Distinct().Count();
    public static Ranked? CustomOrder(ImmutableArray<Ranked> xs) => xs.Max();
    public static bool CultureComparison(string a, string b) => a.StartsWith(b);
    public static bool CurrentComparison(string a, string b) => a.Equals(b, StringComparison.CurrentCulture);
    public static string JoinObjects(ImmutableArray<object> xs) => string.Join(",", xs);
    public static string JoinGeneric(ImmutableArray<Stamp> xs) => string.Join(",", xs);
    public static int[] Shuffled(ImmutableArray<int> xs) => xs.ToArray().Shuffle().ToArray();
    public static bool CustomValue(ImmutableDictionary<int, Eq> map, Eq v) => map.ContainsValue(v);
    public static int CustomGroup(ImmutableArray<Holder> xs) => xs.GroupBy(x => x.Value).Count();
    public static string NestedHandler(ImmutableArray<double> xs) => string.Create(CultureInfo.InvariantCulture, $"{xs.Count(x => $"{x}" == "")}");

    // Preconditions
    public static Exception LastSystemError() => new System.ComponentModel.Win32Exception();
    public static int ExceptionConstructor(int n) => n > 0 ? n : throw new LoggedError();
    public static int ExceptionArgument(int n) => n > 0 ? n : throw new ArgumentException(DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture));
    public static int GuardCompares(Level l) { ArgumentOutOfRangeException.ThrowIfGreaterThan(l, default); return l.Value; }
    public static int AssertArgument(int n) { System.Diagnostics.Debug.Assert(Clock(n) > 0); return n; }
    public static int AssertFormats(int n, Stamp s) { System.Diagnostics.Debug.Assert(n > 0, $"{s}"); return n; }
    public static int AssertObjects(int n, Stamp s) { System.Diagnostics.Debug.Assert(n > 0, "a", "{0}", s); return n; }
    public static int DebugWrite(int n) { System.Diagnostics.Debug.WriteLine("n"); return n; }
    public static Tariff InitCountsInstances() => new() { Counted = 1 };
    public static Tariff InitWritesElement() => new() { Element = 1 };
    public static Tariff InitDefersWrite() => new() { Deferred = 1 };
    public static Tariff InitWritesOther(Tariff t) => new() { Other = t };

    // Creation is no excuse for reaching another object
    public static Binder InnerInitializer(Contract shared) => new(shared) { Inner = { Parent = null } };
    public static Contract ConstructorWritesOther(Contract other) => new(other, 1);
    public static Contract ConstructorDefersWrite() => new("later");
    public static Contract ConstructorWritesElement() => new("element", 1);
    public static Contract ConstructorLocalFunction(int[] target) => new(target, 1);
    public static Contract SetterCountsInConstructor() => new(1m);
    public static Contract SetterCountsInInitializer() => Contract.CreateCounted(1);
    public static Contract ExistingEntity(Contract c) => Contract.Rename(c, "x");
    public static Contract MutatingMethod(Contract c) { c.Close("x"); return c; }
    public static Contract ClockInInitializer() => new(1) { Open = DateTime.UtcNow.Second > 1 };
}
