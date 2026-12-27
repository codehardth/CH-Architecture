using System.Globalization;

namespace Adversarial;

public class Parent { public Parent() => Console.WriteLine(1); }
public sealed class ImplicitChild : Parent { }
public sealed class ExplicitChild : Parent { public ExplicitChild() { } }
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
    public static Primary Block_PrimaryBaseArgument() => new();
    public static Flag Block_ConditionalAnd(Flag a, Flag b) => a && b;
    public static Flag Block_ConditionalOr(Flag a, Flag b) => a || b;
    public static bool Pass_BuiltinAnd(bool a, bool b) => a && b;
}
