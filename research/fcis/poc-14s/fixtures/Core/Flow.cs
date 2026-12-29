#define TRACED
using System.Diagnostics;
namespace Core;

public interface IRule { [Pure] int Apply(int x); } // Unverified
public abstract class Rule { [Pure] public abstract int Apply(int x); } // Unverified
public sealed class Now : IRule { public int Apply(int x) => DateTime.Now.Day; }

public static class Flow
{
    static int factor = 1;
    [Conditional("AUDITED")] static void Audit() => Guid.NewGuid();
    [Conditional("TRACED")] static void Trace() => Guid.NewGuid(); // @trace
    static int Loop(int x) => x <= 0 ? 0 : Loop(x - 1);
    static int Late(int x) => x <= 0 ? DateTime.Now.Day : Late(x - 1); // @late

    [Pure] public static int Recursive(int x) => Loop(x); // Verified
    [Pure] public static int RecursiveClock(int x) => Late(x); // Violation FC012 clock-read@late call
    [Pure] public static int Conditional(bool b) => b ? DateTime.Now.Day : 0; // Violation FC012 clock-read@here
    [Pure] public static int Dispatch(IRule rule) => rule.Apply(1); // Unverified FC012U
#pragma warning disable CS0162
    [Pure] public static int Unreachable() { return 1; return DateTime.Now.Day; } // Unverified FC012
    [Pure] public static int Constant() { if (false) return DateTime.Now.Day; return 1; } // Unverified FC012
#pragma warning restore CS0162
    [Pure] public static int Omitted() { Audit(); return 1; } // Unverified FC012
    [Pure] public static int Included() { Trace(); return 1; } // Violation FC012 id-generation@trace call
    [Pure] public static IEnumerable<Guid> Iterator() { yield return Guid.NewGuid(); } // Unverified FC012
    [Pure] public static int First() { var a = Late(1); return a + DateTime.UtcNow.Day; } // Violation FC012,FC012 clock-read@here
    [Pure] public static int Failure(int x) => x > 0 ? x : throw new ArgumentOutOfRangeException(nameof(x)); // Verified

    public static int Outer(int x)
    {
        [Pure] static int Inner(int y) => y + Guid.NewGuid().GetHashCode(); // Violation FC012,FC012U id-generation@here
        [Pure] static int Clean(int y) => y + 1; // Verified
        return Inner(Clean(x));
    }

    // Unmarked: the same effects, and no contract to break.
    public static Guid Unmarked() => Guid.NewGuid();
}
