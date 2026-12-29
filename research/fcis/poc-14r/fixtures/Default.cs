using System;
using System.Diagnostics.Contracts;
using Renamed = System.Diagnostics.Contracts.PureAttribute;
using Look = Shop.Annotations.PureAttribute;

namespace Shop
{
    public static partial class Prices
    {
        [Pure] public static int Short(int x) => x; // Contract
        [PureAttribute] public static int Long(int x) => x; // Contract
        [System.Diagnostics.Contracts.Pure] public static int Qualified(int x) => x; // Contract
        [global::System.Diagnostics.Contracts.PureAttribute] public static int Rooted(int x) => x; // Contract
        [Renamed] public static int Alias(int x) => x; // Contract
        [EveryFile] public static int GlobalAlias(int x) => x; // Contract
        [method: Pure] public static int Specifier(int x) => x; // Contract
        [Obsolete, Pure] public static int Second(int x) => x; // Contract
        [Pure] public static T Generic<T>(T x) => x; // Contract
        [Pure] public static int Extension(this string x) => x.Length; // Contract
        [Pure] public static int Property => 1; // Contract
        [property: Pure] public static int Explicit => 1; // Contract
        public static int Accessor { [Pure] get => 1; } // Contract
        [Pure] public static partial int Split(int x); // Contract
        public static partial int Split(int x) => x;

        public static int Outer(int x)
        {
            [Pure] static int Inner(int y) => y; // Contract
            Func<int, int> lambda = [Pure] (int y) => y; // UnsupportedTarget
            return lambda(Inner(x));
        }

        // [Pure] in a comment and "[Pure]" in a string are text.
        public static string Text() => "[Pure]";
        [Obsolete] public static int Unrelated(int x) => x;
        [Look] public static int Namesake(int x) => x; // Namesake
        [Shop.Annotations.Pure] public static int QualifiedNamesake(int x) => x; // Namesake
        [Shop.Annotations.Generic.Pure<int>] public static int Arity(int x) => x; // Namesake
        [Shop.Annotations.Holder.Pure] public static int Nested(int x) => x; // Namesake
        [Pure, Look] public static int Both(int x) => x; // Contract Namesake
    }

    [Pure] public class Marked { [Pure] public Marked() { } } // UnsupportedTarget Contract
    [method: Pure] public class Primary(int x) { public int X => x; } // Contract
    [method: Pure] public record Positional(int X); // Contract
    [Pure] public delegate int Rule(int x); // UnsupportedTarget
    public interface IRule { [Pure] int Apply(int x); } // Contract
    public class Members
    {
        [Pure] public event Action? Changed { add { } remove { } } // UnsupportedTarget
        public static int Parameter([Pure] Func<int> f) => f(); // UnsupportedTarget
        [Pure] public int this[int i] => i; // Contract
        [Pure] public static Members operator +(Members a, Members b) => a; // Contract
        [Pure] public static explicit operator int(Members a) => 1; // Contract
        public int Setter { get => 1; [Pure] set { } } // UnsupportedTarget
    }
}

namespace Shop.Annotations
{
    [AttributeUsage(AttributeTargets.All)] public sealed class PureAttribute : Attribute { }
    public static class Holder { public sealed class PureAttribute : Attribute { } }
}

namespace Shop.Annotations.Generic
{
    public sealed class PureAttribute<T> : Attribute { }
}

namespace Shop.Nearest
{
    using Shop.Annotations;
    // The nearest using directive wins, so this short name is not the framework's attribute.
    public static class Scoped { [Pure] public static int F(int x) => x; } // Namesake
}
