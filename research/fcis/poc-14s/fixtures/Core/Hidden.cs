#pragma warning disable CS0660, CS0661
using System.Collections;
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
