using System.Globalization;

namespace Adversarial;

public class Parent { public Parent() => Console.WriteLine(1); }
public sealed class ImplicitChild : Parent { }
public sealed class ExplicitChild : Parent { public ExplicitChild() { } }
public sealed class SeededChild : Random { public SeededChild() { } }
public class Two { public Two() { } public Two(int x = 1) => Console.WriteLine(x); }
public sealed class TwoChild : Two { public TwoChild() { } }
public sealed class Tag : Attribute { public Tag() { } }
// The private overload is out of reach, so the compiler picks the one with a default value.
public class Reads { private Reads() { } public Reads(int x = 1) => Console.WriteLine(x); }
public sealed class ReadsBody : Reads { public ReadsBody() { } }
public sealed class ReadsOmitted : Reads { }
public sealed class ReadsPrimary(int y) : Reads { public int Y => y; }
public class Stores { private Stores() => Console.WriteLine(1); public Stores(int x = 1) { } }
public sealed class StoresBody : Stores { public StoresBody() { } }
public sealed class StoresOmitted : Stores { }
public class Ranked { public Ranked() { } [System.Runtime.CompilerServices.OverloadResolutionPriority(1)] public Ranked(int x = 1) => Console.WriteLine(x); }
public sealed class RankedBody : Ranked { public RankedBody() { } }
public sealed class RankedOmitted : Ranked { }
public class Either { public Either(int x = 1) { } public Either(params string[] s) => Console.WriteLine(1); }
public class Sack : List<int> { public Sack() => Console.WriteLine(1); }
public class Packed { public Packed(params Sack all) { } }
public sealed class PackedBody : Packed { public PackedBody() { } }
public sealed class PackedOmitted : Packed { }
public sealed class EitherBody : Either { public EitherBody() { } }
public class ParentArg(int value) { public int Value => value; }
public sealed class Primary() : ParentArg(DateTime.UtcNow.Second) { }
public sealed class Flag
{
    public static bool operator true(Flag x) => DateTime.UtcNow.Second > 0;
    public static bool operator false(Flag x) => DateTime.UtcNow.Second == 0;
    public static Flag operator &(Flag a, Flag b) => b;
    public static Flag operator |(Flag a, Flag b) => b;
}

public static partial class Cases
{
    public static ImplicitChild Block_ImplicitBase() => new();
    public static ExplicitChild Block_ExplicitBase() => new();
    public static SeededChild Block_LibraryBase() => new();
    public static TwoChild Pass_OverloadWithoutParameters() => new();
    public static Tag Pass_AttributeBase() => new();
    public static ReadsBody Block_AccessibleOverload() => new();
    public static ReadsOmitted Block_AccessibleOverloadWithoutBody() => new();
    public static ReadsPrimary Block_AccessibleOverloadPrimary() => new(1);
    public static StoresBody Pass_InaccessibleEffect() => new();
    public static StoresOmitted Pass_InaccessibleEffectWithoutBody() => new();
    public static RankedBody Block_OverloadPriority() => new();
    public static RankedOmitted Review_OverloadPriorityWithoutBody() => new();
    public static PackedBody Block_CollectionForBase() => new();
    public static PackedOmitted Review_CollectionForBaseWithoutBody() => new();
    public static EitherBody Pass_CompilerChoosesOverload() => new();
    public static Primary Block_PrimaryBaseArgument() => new();
    public static Flag Block_ConditionalAnd(Flag a, Flag b) => a && b;
    public static Flag Block_ConditionalOr(Flag a, Flag b) => a || b;
    public static bool Pass_BuiltinAnd(bool a, bool b) => a && b;
}

public sealed record Quote(int Amount, int Tax)
{
    public int Amount => DateTime.UtcNow.Second;
}
public sealed record PlainQuote(int Amount, int Tax);
public sealed class Rate
{
    public static implicit operator int(Rate r) => DateTime.UtcNow.Second;
}
public sealed class SplitRate
{
    public void Deconstruct(out Rate rate, out int n) { rate = new(); n = 1; }
}

public static partial class Cases
{
    public static int Block_DeconstructGetter(Quote q) { var (x, _) = q; return x; }
    public static int Block_DiscardGetter(Quote q) { var (_, tax) = q; return tax; }
    public static bool Block_PatternGetter(Quote q) => q is (> 5, _);
    public static int Block_TupleConversion((Rate, int) pair) { (int x, int y) = pair; return x + y; }
    public static int Block_ElementConversion(SplitRate pair) { (int x, int y) = pair; return x + y; }
    public static int Pass_OrdinaryRecord(PlainQuote q) { var (x, y) = q; return x + y; }
}

public class Resource : IDisposable { public void Dispose() { } }
public sealed class Writer : Resource, IDisposable
{
    void IDisposable.Dispose() => Console.WriteLine(1);
}
public record Item(int Id);
public sealed record Changed(int Id) : Item(Id)
{
    private Changed(Changed other) : base(other) => Console.WriteLine(1);
}
public record Audit(int Id)
{
    protected Audit(Audit other) { Console.WriteLine(1); Id = other.Id; }
}
public sealed record Entry(int Id) : Audit(Id);
public class TextBase { public override string ToString() => DateTime.UtcNow.Year.ToString(); }
public sealed class Shadow : TextBase { public new string ToString() => "constant"; }

public static partial class Cases
{
    public static int Review_OpenDispose(Resource r) { using (r) return 1; }
    public static int Block_ExactDispose(Writer r) { using (r) return 1; }
    public static Item Review_VirtualClone(Item x) => x with { };
    public static Changed Block_ExactClone(Changed x) => x with { };
    public static Entry Block_InheritedCopy(Entry x) => x with { };
    public static string Block_HiddenInterpolation(Shadow x) => $"{x}";
    public static string Block_HiddenConcat(Shadow x) => "" + x;
    public static string Pass_ExplicitHiddenMethod(Shadow x) => x.ToString();
}

public static partial class Cases
{
    public static int Review_InnerIterator(IEnumerable<int>[] xs) => xs.SelectMany(x => x).Sum();
    public static int Review_CapturedIterator(int[] xs, IEnumerable<int> ys) => xs.SelectMany(_ => ys).Sum();
    public static int Review_InnerQuery(IEnumerable<int>[] xs) => (from g in xs from n in g select n).Sum();
    public static int Pass_InnerArray(int[][] xs) => xs.SelectMany(x => x).Sum();
    public static int Review_GroupKeys(IGrouping<int, int>[] xs) => xs.Sum(g => g.Key);
    public static int Review_GroupEnumeration(IGrouping<int, int>[] xs) => xs.Sum(g => g.Count());
    public static int Pass_KnownGroups(int[] xs) => xs.GroupBy(i => i).Sum(g => g.Key);
    public static DateTime Review_Calendar(Calendar cal) => new DateTime(2001, 1, 1, cal);
    public static DateOnly Review_DateOnlyCalendar(Calendar cal) => new DateOnly(2001, 1, 1, cal);
    public static DateTime Pass_Date() => new DateTime(2001, 1, 1);
    public static string Review_NullCulture(string s) => s.Replace("I", "@", true, null);
    public static string Pass_InvariantReplace(string s) => s.Replace("I", "@", true, CultureInfo.InvariantCulture);
    public static string Review_InnerConcat(double x) => string.Create(CultureInfo.InvariantCulture, $"{("amount " + x)}");
    public static string Review_InnerFormat(double x) => string.Create(CultureInfo.InvariantCulture, $"{($"amt {x}")}");
    public static string Review_Zone(DateTime d) => string.Create(CultureInfo.InvariantCulture, $"{d:zzz}");
    public static string Review_ZoneKind(DateTime d) => string.Create(CultureInfo.InvariantCulture, $"{d:K}");
    public static string Pass_InvariantNumber(double x) => string.Create(CultureInfo.InvariantCulture, $"{x:N2}");
}

// A with-expression copies the reference, not the storage behind it.
public ref struct AliasedInit(ref int storage)
{
    private ref int target = ref storage;
    private readonly ref int fixedTarget = ref storage;
    private int owned;
    public int Write { init => target = value; }
    public int WriteFixed { init => fixedTarget = value; }
    public int Local { get => owned; init => owned = value; }
}

public static partial class Cases
{
    public static AliasedInit Block_InitThroughRef(AliasedInit x) => x with { Write = 9 };
    public static AliasedInit Block_InitThroughReadonlyRef(AliasedInit x) => x with { WriteFixed = 9 };
    public static AliasedInit Pass_InitOwnedField(AliasedInit x) => x with { Local = 9 };

    // The argument could be a GetViewBetween view with a user-supplied comparer.
    public static int Review_SortedSetCount(SortedSet<int> xs) => xs.Count;
    public static int Review_SortedSetLinqCount(SortedSet<int> xs) => xs.Count();
    public static int Pass_HashSetCount(HashSet<int> xs) => xs.Count;
}

// Construction owns the new object, not what a ref field or another object points to.
public ref struct AliasedField(ref int storage)
{
    public ref int Target = ref storage;
    public int Owned;
    public ref int Through => ref Target;
}
public struct Assigned { public int Value; public Assigned(int v) { Value = v; } }
public class Node { public Node? Next { get; set; } public int Value { get; set; } }
public sealed class Chain : Node { public Chain(Node next, int v) { Next = next; Next.Value = v; } }
public sealed class Link : Node { public Link(int v) { base.Value = v; } }

public static partial class Cases
{
    public static int Block_InitializerThroughRef(int[] xs) { var a = new AliasedField(ref xs[0]) { Target = 9 }; return a.Owned; }
    public static int Block_InitializerThroughRefProperty(int[] xs) { var a = new AliasedField(ref xs[0]) { Through = 9 }; return a.Owned; }
    public static Assigned Pass_StructConstructor(int v) => new(v);
    public static Chain Block_ConstructorWritesArgument(Node next) => new(next, 1);
    public static Link Pass_BaseProperty(int v) => new(v);
    public static Node Block_NestedInitializer(Node shared) => new Node { Next = shared }.Next is { } n ? new Chain(n, 2) { Next = { Value = 3 } } : shared;
    public static Node Block_ExistingObject(Node shared) { shared.Value = 1; return shared; }
    public static Node Block_LocalAlias(Node shared) { var local = shared; local.Value = 1; return local; }
    public static T Block_GenericNew<T>() where T : Node, new() => new T { Value = 1 };
}

public static partial class Cases
{
    public static int Pass_TupleRead((int Id, int Count) input) => input.Count;
    public static void Block_TupleWrite(ref (int Id, int Count) input) => input.Count++;
    public static int Block_TupleReceiver() => (Id: 3, Day: DateTime.Now.Day).Day;
    public static string Pass_GuidText(Guid id) => id.ToString();
    public static string Block_GuidCreation() => Guid.NewGuid().ToString();
    public static string Review_GuidProvider(Guid id, IFormatProvider provider) => id.ToString("N", provider);
    public static int Pass_LocalList() { var xs = new List<int>(); var ys = xs; ys.Add(2); return xs.Count; }
    public static void Block_ExternalList(List<int> xs) => xs.Add(2);
    public static List<int> Review_ReturnList() { var xs = new List<int>(); xs.Add(1); return xs; }
    public static void Review_Mixed(List<int> input) { var xs = new List<int>(); xs = input; xs.Add(1); }
    public static object Review_View() { var xs = new List<int>(); xs.Clear(); return xs.AsReadOnly(); }
    public static void Block_ListClock() { var xs = new List<int>(); xs.Add(DateTime.Now.Day); }
}

public static partial class Cases
{
    public static ref int Review_TupleRefReturn(ref (int Id, int Count) input) => ref input.Count;
    public static ref int Review_TupleRefConditional(ref (int Id, int Count) input, bool b)
        => ref (b ? ref input.Id : ref input.Count);
    public static void Block_ConditionalList(List<int>? xs) => xs?.Add(1);
    public static void Block_ConditionalAlias(List<int>? xs) { var alias = xs; alias?.Clear(); }
    public static void Block_CastList(List<int> xs) => ((List<int>)xs).Add(2);
    public static void Pass_ConditionalLocal() { var xs = new List<int>(); xs?.Add(1); }
    public static void Review_ReboundList(List<int> xs, bool b) { if (b) xs = new(); xs?.Add(1); }
}

public sealed class Bag { public readonly List<int> Items = new(); }
public static partial class Cases
{
    public static ref int Review_ParenthesizedTuple(ref (int Id, int Count) input) { return ref (input.Id); }
    public static void Block_ListField(Bag bag) => bag.Items.Add(1);
    public static void Review_ReboundField(Bag bag, bool b) { if (b) bag = new Bag(); bag.Items.Add(1); }
    public static List<int> Review_CastEscape() { var a = new List<int>(); var b = (List<int>)a; b.Add(1); return a; }
    public static void Block_ConditionalClock(List<int>? input) => input?.Add(DateTime.UtcNow.Day);
    public static void Review_ConditionalCapture() { var a = new List<int>(); void Later() => a?.Clear(); Later(); }
}
