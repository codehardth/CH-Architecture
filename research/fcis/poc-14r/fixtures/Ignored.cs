#pragma warning disable CS0657, CS0658, CS8907 // The compiler ignores a specifier that does not fit.
using System.Diagnostics.Contracts;
namespace Shop;

public class Ignored
{
    [property: Pure] public static int OnMethod(int x) => x; // UnsupportedTarget
    [bogus: Pure] public static int Unknown(int x) => x; // UnsupportedTarget
    [event: Pure] public static int Event(int x) => x; // UnsupportedTarget
    [method: Pure] public static int Property => 1; // UnsupportedTarget
    public int Count => 1;
    public static int Parameter([property: Pure] int Count) => Count; // UnsupportedTarget
    [Pure] public int Twice { [Pure] get => 1; } // Contract Contract
    [field: MyCompany.Domain.Pure] public int Stored { get; set; } // UnsupportedTarget
}
[method: Pure] public class NoPrimary { } // UnsupportedTarget
[method: Pure] public interface INoPrimary { } // UnsupportedTarget
[method: Pure] public enum Choice { None } // UnsupportedTarget
[method: Pure] public delegate int Rule(int x); // UnsupportedTarget
public class Plain([property: Pure] int x) { public int X => x; } // UnsupportedTarget
public record Own([property: Pure] int U) { public int U { get; } = U; } // UnsupportedTarget
public record Parent(int U);
public record Child([property: Pure] int U) : Parent(U); // UnsupportedTarget
