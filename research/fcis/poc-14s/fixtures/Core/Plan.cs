// Label: verdict, "gap" if code was not followed, open findings, findings set aside with ~, +N for N effects,
// then the first effect as category@site and each step before it as kind:member.
using System.Linq.Expressions;
using Domain;
namespace Core;

/// <summary>The cases named in the roadmap.</summary>
public static class Plan
{
    [Pure] public static int Calculation(int units, int price) => units * price; // Verified
    [Pure] public static Guid DirectId() => Guid.NewGuid(); // Violation id-generation@here
    [Pure] public static int HelperClock(int days) => Helper().Day + days; // Violation clock-read@helper-clock call:Helper
    static DateTime Helper() => DateTime.UtcNow; // @helper-clock
    [Pure] public static void CallerList(List<int> list) => list.Add(1); // Violation external-mutation@here
    [Pure] public static int UnknownDelegate(Func<int> rule) => rule(); // Unverified FC012U
    [Pure] public static int Both(Func<int> rule) => rule() + Guid.NewGuid().GetHashCode(); // Violation FC012U FC012U id-generation@here

    // References that prove nothing.
    [Pure] public static string NameOnly() => nameof(DateTime.UtcNow); // Verified ~FC012
    [Pure] public static int UncalledGroup(int x) { Func<Guid> make = Guid.NewGuid; return x; } // Verified ~FC012
    [Pure] public static int UnevaluatedExpression(int x) { Expression<Func<DateTime>> read = () => DateTime.UtcNow; return x; } // Verified ~FC012 ~FC012U
    // Their controls.
    [Pure] public static DateTime DirectClock() => DateTime.UtcNow; // Violation clock-read@here
    [Pure] public static Guid CalledGroup() { Func<Guid> make = Guid.NewGuid; return make(); } // Violation ~FC012U id-generation@here delegate:Invoke
    [Pure] public static int NameThenRead() { var name = nameof(DateTime.UtcNow); return DateTime.UtcNow.Day; } // Violation ~FC012 clock-read@here

    // Across projects.
    [Pure] public static int OtherProject(int x) => Clock.Double(x); // Verified
    [Pure] public static DateTime OtherProjectClock() => Clock.Indirect(); // Violation clock-read@clock-in-domain call:Indirect call:Read
    [Pure] public static void OtherProjectList(List<int> list) => Clock.Append(list); // Violation external-mutation@append-in-domain call:Append
    // The marker inside the DLL is a claim by its author. It does not verify the call.
    [Pure] public static int Opaque(int x) => Vendor.Rates.Get(x); // Unverified FC012U
}
