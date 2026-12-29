namespace Core;

public sealed class Order
{
    public int Units { get; set; }
    public int Rank;
    public List<int> Lines = new();
    static int counter; // FC012 on the declaration belongs to nobody's trace.

    [Pure] public int Read() => Units; // Verified
    [Pure] public void Rename(int units) => Units = units; // Violation FC012 external-write@here
    [Pure] public int Total => Units + DateTime.Now.Day; // Violation FC012 clock-read@here
    [Pure] public int Stored { get; } // Verified
    [Pure] public static int Counted() => ++counter; // Violation FC012,FC012 mutable-global-state@here
    [Pure] public static int Global() => counter; // Violation FC012 mutable-global-state@here
}

public struct Point { public int X; [Pure] public void Move() => X = 1; } // Violation FC012 external-write@here

public static class Ownership
{
    static void Set(Order order) => order.Units = 1; // @set-order
    static void SetRef(ref int x) => x = 1; // @set-ref

    [Pure] public static void Parameter(Order order) => order.Units = 1; // Violation FC012 external-write@here
    [Pure] public static void Alias(Order order) { var o = order; o.Rank = 1; } // Violation FC012 external-write@here
    [Pure] public static void ThroughHelper(Order order) => Set(order); // Violation FC012 external-write@set-order call
    [Pure] public static void Element(Order[] orders) { foreach (var o in orders) o.Rank = 1; } // Violation FC012 external-write@here
    [Pure] public static void Slot(int[] xs) => xs[0] = 1; // Violation FC012 external-write@here
    [Pure] public static void ByRef(ref int x) => SetRef(ref x); // Violation FC012,FC012U external-write@set-ref call
    [Pure] public static void Nested(Order order) => order.Lines.Add(1); // Violation FC012 external-mutation@here

    // Strict policy blocks these writes. The object is new or a copy, so nobody else sees a change.
    [Pure] public static int Fresh() { var o = new Order(); o.Rank = 1; return 1; } // Unverified FC012
    [Pure] public static int FreshHelper() { var o = new Order(); Set(o); return 1; } // Unverified FC012
    [Pure] public static int Copy(Point p) { p.X = 1; return p.X; } // Unverified FC012
    [Pure] public static int LocalRef() { var x = 0; SetRef(ref x); return x; } // Unverified FC012,FC012U
    [Pure] public static int LocalList() { var xs = new List<int>(); xs.Add(1); return xs.Count; } // Verified
    [Pure] public static int Rebound(Order order) { order = new Order(); order.Rank = 1; return 1; } // Unverified FC012
}
