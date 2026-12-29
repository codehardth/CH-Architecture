#pragma warning disable CS0660, CS0661
using System.Collections;
using System.Diagnostics.CodeAnalysis;
namespace Core;

public static class State
{
    public static int Hits;
    public static int Current { get; set; }
    public static int[] Cells { get; } = new int[1];
    public static int Limit { get; } = 3;
    [Pure] public static int Marked { get; set; } // Unverified gap
}
public class Made { public int V; public Made() => V = ++State.Hits; }
public class Bag : IEnumerable { public void Add(int x) => State.Hits += x; public IEnumerator GetEnumerator() => throw new InvalidOperationException(); }
public readonly struct Tmp
{
    public static implicit operator Tmp(int x) { State.Hits++; return default; }
    public static bool operator ==(Tmp a, Tmp b) { State.Hits++; return true; }
    public static bool operator !=(Tmp a, Tmp b) => false;
}
public class Acc
{
    public static int operator +(Acc a, int x) => x;
    public static implicit operator Acc(int x) { State.Hits++; return new(); }
}
public sealed record Priced(int Units, int Price);

/// <summary>Code that the policy trace does not see. Its silence is no proof.</summary>
public static class Hidden
{
    static T Make<T>() where T : new() => new();
    [Pure] public static int StaticProperty() => State.Current; // Unverified gap
    [Pure] public static int StaticArray() => State.Cells[0]; // Unverified gap
    [Pure] public static int StaticConstant() => State.Limit; // Verified
    [Pure] public static object TypeParameter() => Make<Made>(); // Unverified gap
    [Pure] public static object Collection() { Bag b = [1, 2]; return b; } // Unverified gap
    [Pure] public static int ElementConversion(int[] xs) { foreach (Tmp t in xs) { } return 1; } // Unverified gap
    [Pure] public static bool TupleEquality(Tmp a, Tmp b) => (a, 1) == (b, 1); // Unverified gap
    [Pure] public static int CompoundConversion() { var a = new Acc(); a += 1; return 1; } // Unverified gap
    [Pure] public static int Records(int x) => new Priced(x, 2).Units; // Verified
}

public static class Jumps
{
    static int Run(Func<int> f) => f();
    [Pure] public static int Label(int x, Func<int> rule) { if (x > 0) goto L; return Run(() => 1); L: return Run(rule); } // Unverified FC012U ~FC012U
    [Pure] public static int LabelClock(int x) { if (x > 0) goto L; return 1; L: return DateTime.Now.Day; } // Violation clock-read@here
    [Pure] public static int GroupInLibrary(Func<int>[] rules) => Run(() => 1) + rules.Sum(Run); // Unverified gap FC012U FC012U
    [Pure] public static int Twice(Func<int> rule, int n) => n > 0 ? Run(rule) + Twice(() => 1, n - 1) : 0; // Unverified gap FC012U FC012U

    const bool Debugging = false;
    [Pure] public static bool ConstantAnd() => Debugging && DateTime.Now.Day > 1; // Unverified FC012
    [Pure] public static bool ConstantOr() => !Debugging || DateTime.Now.Day > 1; // Unverified FC012
    [Pure] public static string ConstantCoalesce() => "x" ?? DateTime.Now.Day.ToString(); // Unverified FC012 FC012U
    [Pure] public static int ConstantSwitch() => 1 switch { 1 => 1, _ => DateTime.Now.Day }; // Unverified gap FC012
    [Pure] public static int ImplicitAdd() { var list = new List<Func<Guid>> { Guid.NewGuid }; return 1; } // Unverified FC012 FC012U
}

public struct Pt
{
    public int X;
    public Order Ref;
    public void Move() => X = 1; // @pt-move
    public void Renew() => Ref = new Order();
    public void Touch() => Ref.Rank = 1; // @pt-touch
}
public sealed class Holder
{
    public Pt Spot;
    public readonly Pt Fixed;
    public Pt Copy { get; set; }
    public Order Lazy { get => new Order(); set => field = value; }
}

/// <summary>A copied struct has its own fields. The objects it refers to are still the caller's.</summary>
public static class Structs
{
    [Pure] public static int Copied(Pt p) { p.Move(); return p.X; } // Unverified FC012
    [Pure] public static void CopiedFields(Pt p) => p.Touch(); // Violation external-write@pt-touch call:Touch
    [Pure] public static int Refreshed(Pt p) { p.Renew(); p.Ref.Rank = 1; return 1; } // Unverified FC012 FC012
    [Pure] public static void InPlace(Pt[] ps) => ps[0].Move(); // Violation external-write@pt-move call:Move
    [Pure] public static void Field(Holder h) => h.Spot.Move(); // Violation external-write@pt-move call:Move
    [Pure] public static void ByRef(ref Pt p) => p.Move(); // Violation external-write@pt-move call:Move
    [Pure] public static int Loop(List<Pt> ps) { foreach (var p in ps) p.Move(); return 1; } // Unverified FC012
    [Pure] public static int Local(Pt[] ps) { var q = ps[0]; q.Move(); return q.X; } // Unverified FC012
    [Pure] public static int Property(Holder h) { h.Copy.Move(); return 1; } // Unverified FC012
    [Pure] public static int ReadOnlyField(Holder h) { h.Fixed.Move(); return 1; } // Unverified FC012
    [Pure] public static int Replaced(Pt p) { p.Ref = new Order(); p.Ref.Rank = 1; return 1; } // Unverified FC012 FC012
    [Pure] public static int FreshGetter(Holder h) { h.Lazy.Rank = 1; return 1; } // Unverified FC012
    [Pure] public static int Realias(ref int x, ref int y) { x = ref y; return x; } // Unverified FC012
    [Pure] public static int RealiasLocal(ref int x) { var a = new int[1]; x = ref a[0]; x = 1; return x; } // Unverified FC012 FC012
}

public static class SharedIds { [Pure] public static int Call() => FileLocal.Two(); } // Unverified gap FC012

public readonly struct Tm
{
    public static implicit operator Tm(int x) { State.Hits++; return default; }
    public static implicit operator int(Tm x) { State.Hits++; return 0; }
}
public class Lg
{
    public static bool operator true(Lg x) => State.Current > 0;
    public static bool operator false(Lg x) => State.Current > 0;
    public static Lg operator &(Lg a, Lg b) => a;
}
public class Compared : IComparable { public int CompareTo(object? o) => DateTime.Now.Day; }

public static class Unseen
{
    static int Run(Func<IComparable> f) => f().CompareTo(1);
    static IComparable Create() => new Compared();
#pragma warning disable FC012
    [Pure] public static DateTime Pragma() => DateTime.UtcNow; // Violation clock-read@here
#pragma warning restore FC012
    [SuppressMessage("Architecture", "FC012")] [Pure] public static DateTime Suppressed() => DateTime.UtcNow; // Violation clock-read@here
    [Pure] public static int SameStart() => Run(Create); // Unverified FC012U ~FC012U
    [Pure] public static int Dynamic(dynamic d) { int x = d; return x; } // Unverified gap
    [Pure] public static object DynamicAdd(dynamic d) => d + 1; // Unverified gap
    [Pure] public static bool Positional(object o) => o is (1, 2); // Unverified gap
    [Pure] public static int SpreadElements(int[] xs) { Tm[] t = [.. xs]; return t.Length; } // Unverified gap
    [Pure] public static int TupleElements((int, int) t) { (Tm, int) u = t; return u.Item2; } // Unverified gap
    [Pure] public static long WiderTuple((int, int) t) { (long, int) u = t; return u.Item1; } // Verified
    [Pure] public static int Increment(Tm t) { t++; return 1; } // Unverified gap
    [Pure] public static object ShortCircuit(Lg a, Lg b) => a && b; // Unverified gap
    [Pure] public static int Query(int[] xs) => (from x in xs select x * 2).Sum(); // Verified
    [Pure] public static int OtherProjectProperty(Domain.Account a) => a.Units; // Verified
    [Pure] public static int OtherProjectStatic() => Domain.Account.Latest; // Unverified gap
    [Pure] public static void OtherProjectWrite(Domain.Account a) => a.Units = 1; // Violation external-write@here
}

public static class Config
{
    static T Make<T>() where T : new() => new();
    public static int Limit { get; } = ((Made)Make<Made>()).V;
}
public static class Started { public static readonly int Value = State.Current; }
public static class Origins { public static readonly Pt Origin = new Pt { Ref = new Order() }; }
public static class Statics
{
    [Pure] public static int PropertyInitializer() => Config.Limit; // Unverified gap
    [Pure] public static int FieldInitializer() => Started.Value; // Unverified gap
    [Pure] public static int StructReference() => Origins.Origin.Ref.Rank; // Unverified gap
}

public struct Pq
{
    public int X;
    public Order Ref;
    public Order Setter { set => Ref = value; }
    public void Move() => X = 1;
    public readonly void MoveCopy() => Move();
}
public static class Chains
{
    const bool Debugging = false;
    [Pure] public static bool And(bool flag) => Debugging && flag && DateTime.Now.Day > 1; // Unverified FC012
    [Pure] public static int Choice(bool flag) => Debugging && flag ? DateTime.Now.Day : 0; // Unverified FC012
    [Pure] public static int NonShort(bool flag) => Debugging & flag ? DateTime.Now.Day : 0; // Unverified FC012
    [Pure] public static int NestedChoice(bool flag) => (Debugging ? flag : false) ? DateTime.Now.Day : 0; // Unverified FC012
    [Pure] public static int ConstantPattern() => Debugging is true ? DateTime.Now.Day : 0; // Unverified FC012
    [Pure] public static int StructSetter(Pq p) { p.Setter = new Order(); p.Ref.Rank = 1; return 1; } // Unverified FC012 FC012 FC012
    [Pure] public static int ReadOnlyMember(ref Pq p) { p.MoveCopy(); return p.X; } // Unverified FC012
}

// Static initializers that read each other, alone, in a cycle and through many paths.
public static class Limits
{
    public static readonly int Min = 1;
    public static readonly int Max = Min + 9;
    public static int Free(int x) => x + 1;
    [Pure] public static int Top() => Max; // Verified
}
public static class Left { public static readonly int X = Right.Y + 1; public static readonly int Z = 2; }
public static class Right { public static readonly int Y = Left.Z; }
public static class LeftBad { public static readonly int X = RightBad.Y + 1; public static readonly int Z = State.Current; }
public static class RightBad { public static readonly int Y = LeftBad.Z; }
public class Raised
{
    event Action Changed = Boot();
    static Action Boot() { State.Hits++; return () => { }; }
    public void Raise() => Changed();
}
public static class Initializers
{
    [Pure] public static int CallOnly() => Limits.Free(1); // Verified
    [Pure] public static int Cycle() => Left.X + Right.Y; // Verified
    [Pure] public static int CycleWithState() => RightBad.Y + LeftBad.X; // Unverified gap
    [Pure] public static int ManyPaths() => K0.X; // Verified
    [Pure] public static object Event() => new Raised(); // Unverified gap
}
public static class K0 { public static readonly int X = K1.X + K1.Y; public static readonly int Y = K1.X + K1.Y; }
public static class K1 { public static readonly int X = K2.X + K2.Y; public static readonly int Y = K2.X + K2.Y; }
public static class K2 { public static readonly int X = K3.X + K3.Y; public static readonly int Y = K3.X + K3.Y; }
public static class K3 { public static readonly int X = K4.X + K4.Y; public static readonly int Y = K4.X + K4.Y; }
public static class K4 { public static readonly int X = K5.X + K5.Y; public static readonly int Y = K5.X + K5.Y; }
public static class K5 { public static readonly int X = K6.X + K6.Y; public static readonly int Y = K6.X + K6.Y; }
public static class K6 { public static readonly int X = K7.X + K7.Y; public static readonly int Y = K7.X + K7.Y; }
public static class K7 { public static readonly int X = K8.X + K8.Y; public static readonly int Y = K8.X + K8.Y; }
public static class K8 { public static readonly int X = K9.X + K9.Y; public static readonly int Y = K9.X + K9.Y; }
public static class K9 { public static readonly int X = K10.X + K10.Y; public static readonly int Y = K10.X + K10.Y; }
public static class K10 { public static readonly int X = K11.X + K11.Y; public static readonly int Y = K11.X + K11.Y; }
public static class K11 { public static readonly int X = K12.X + K12.Y; public static readonly int Y = K12.X + K12.Y; }
public static class K12 { public static readonly int X = K13.X + K13.Y; public static readonly int Y = K13.X + K13.Y; }
public static class K13 { public static readonly int X = K14.X + K14.Y; public static readonly int Y = K14.X + K14.Y; }
public static class K14 { public static readonly int X = 1; public static readonly int Y = 2; }

// The compiler adds the call to a base constructor. No operation in the body shows it.
public class Dice : Random
{
    [Pure] public Dice() { } // Violation restricted-operation@here
}
public class SeededDice : Random { public SeededDice() { } } // @dice-base
public class ParameterlessDice : Random { }
public class Stamped { public int Year; public Stamped() { Year = DateTime.UtcNow.Year; } } // @base-clock
public class Receipt : Stamped
{
    [Pure] public Receipt() { } // Violation clock-read@base-clock base:Stamped
}
public class Numbered { public int Id; public Numbered() { Id = 1; } public Numbered(int id = 2) { Id = DateTime.UtcNow.Day; } }
public class Tag : Attribute { public Tag() { } }
public static class BaseCalls
{
    [Pure] public static object Library() => new SeededDice(); // Violation restricted-operation@dice-base new:SeededDice
    [Pure] public static object NoConstructor() => new ParameterlessDice(); // Unverified gap FC012U
    [Pure] public static object Framework() => new Tag(); // Verified
}
public class Invoice : Numbered
{
    [Pure] public Invoice() { } // Verified
}
public class Batch : System.Collections.ObjectModel.Collection<int>
{
    [Pure] public Batch() { } // Unverified FC012U
}
public class Shipped : Domain.Dated
{
    [Pure] public Shipped() { } // Violation clock-read@dated-in-domain base:Dated
}
public class Ledger { public int Day; private Ledger() { Day = DateTime.UtcNow.Day; } public Ledger(int day = 1) { Day = day; } }
public class Journal : Ledger
{
    [Pure] public Journal() { } // Verified
}
public partial class Split : Random
{
    [Pure] public partial Split(); // Violation FC012U restricted-operation@split-body
    public partial Split() { } // @split-body
}
public class Level0 { public int Value; public Level0() { Value = 1; } }
public class Level1 : Level0 { public Level1() { } }
public class Level2 : Level1 { public Level2() { } }
public class Level3 : Level2 { public Level3() { } }
public class Level4 : Level3 { public Level4() { } }
public class Level5 : Level4 { public Level5() { } }
public class Level6 : Level5 { public Level6() { } }
public class Level7 : Level6 { public Level7() { } }
public class Level8 : Level7 { public Level8() { } }
public class Level9 : Level8 { public Level9() { } }
public class Level10 : Level9 { public Level10() { } }
public class Level11 : Level10 { public Level11() { } }
public class Level12 : Level11 { public Level12() { } }
public class Level13 : Level12 { public Level13() { } }
public class Level14 : Level13 { public Level14() { } }
public class Level15 : Level14 { public Level15() { } }
public class Level16 : Level15
{
    [Pure] public Level16() { } // Verified
}
public class Jar { public Jar(params System.Net.CookieCollection cookies) { } }
public class CookieJar : Jar
{
    [Pure] public CookieJar() { } // Unverified FC012U
}
