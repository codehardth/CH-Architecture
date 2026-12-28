using System;
using System.Collections.Generic;
namespace Shop;

public class Order
{
    readonly List<int> items = new(); // clean initial
    static readonly List<int> shared = new(); // clean global-initial
    public void Add() => items.Add(1); // block entity-list
    public static void External(List<int> list) => list.Add(1); // block parameter
    public static void Global() => shared.Clear(); // block+review shared
    public static void ViaAlias(List<int> list) { var a = list; a.Add(1); } // block external-alias
    public static void ViaInterface(IList<int> list) => list.Add(1); // review interface
    public static int Local() { var a = new List<int>(); a.Add(2); a.Clear(); return a.Count; } // clean fresh
    public static int Copy() { var a = new List<int>(2); a.Add(1); return a.ToArray()[0]; } // clean snapshot
    public static int Alias() { var a = new List<int>(); var b = a; b.Add(1); return a.Count; } // clean alias
    public static void Nested() { var a = new List<int>(); a.Add(DateTime.Now.Day); } // block nested-clock
    public static List<int> Leak() { var a = new List<int>(); a.Add(1); return a; } // review returned
    public static object View() { var a = new List<int>(); a.Add(1); return a.AsReadOnly(); } // review+review view
    public static object AliasLeak() { var a = new List<int>(); var b = a; a.Clear(); return b; } // review escaped-alias
    public static Action Capture() { var a = new List<int>(); return () => a.Add(1); } // review captured
    public static void Later() { var a = new List<int>(); void Add() => a.Add(1); Add(); } // review local-function
    public static void Pass(Action<List<int>> send) { var a = new List<int>(); send(a); a.Add(1); } // review+review passed
    public static void Replace(List<int> input) { var a = new List<int>(); a = input; a.Add(1); } // review reassigned
    public static void Conditional(bool b, List<int> input) { var a = b ? new List<int>() : input; a.Add(1); } // review branch
    public static void Sort() { var a = new List<string>(); a.Sort(); } // review ordering
    public static void Sequence(IEnumerable<int> xs) { var a = new List<int>(xs); a.Add(1); } // review+review deferred
    public static bool Equality(object item) { var a = new List<object>(); return a.Remove(item); } // review equality
    public static void Range(List<int> xs, IEnumerable<int> ys) => xs.AddRange(ys); // block+review external-sequence
    public static void Assign(List<int> xs) => xs[0] = 1; // block+review index-write
    public static void RefLeak() { var a = new List<int>(); ref var b = ref a; a.Add(1); } // review byref
    public void State(int n) => Units = n; // self approved
    public int Units { get; private set; }
}
