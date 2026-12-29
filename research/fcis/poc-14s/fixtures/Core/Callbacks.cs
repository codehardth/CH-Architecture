namespace Core;

public static class Callbacks
{
    static T Provide<T>(Func<T> f) => f();
    static T Forward<T>(Func<T> f) => Provide(f);
    static int Ignore(Func<Guid> f) => 1;
    static Guid Replace(Func<Guid> f) { f = Guid.NewGuid; return f(); }
    static Guid ReadNow() => Guid.NewGuid(); // @read-now
    static int One() => 1;

    [Pure] public static int FixedLambda() => Provide(() => 1); // Verified ~FC012U ~FC012U
    [Pure] public static int FixedGroup() => Forward(One); // Verified ~FC012U
    [Pure] public static Guid KnownId() => Provide(Guid.NewGuid); // Violation ~FC012U id-generation@here call:Provide delegate:Invoke
    [Pure] public static Guid ForwardedId() => Forward(Guid.NewGuid); // Violation ~FC012U id-generation@here call:Forward call:Provide delegate:Invoke
    [Pure] public static Guid LambdaId() => Forward(() => Guid.NewGuid()); // Violation ~FC012U ~FC012U id-generation@here call:Forward call:Provide delegate:Invoke lambda:lambda
    [Pure] public static Guid SourceGroup() => Provide(ReadNow); // Violation ~FC012U id-generation@read-now call:Provide delegate:Invoke method-group:ReadNow
    [Pure] public static int NeverCalled() => Ignore(Guid.NewGuid); // Verified ~FC012
    [Pure] public static int Captured(int x) => Provide(() => x); // Unverified FC012U ~FC012U
    [Pure] public static int Mixed(Func<int> rule) => Provide(() => 1) + Provide(rule); // Unverified FC012U ~FC012U
    [Pure] public static Guid Replaced() => Replace(() => Guid.Empty); // Unverified FC012 FC012U FC012U
    [Pure] public static Func<Guid> Returned() => Guid.NewGuid; // Unverified FC012
    [Pure] public static Func<DateTime> ReturnedLambda() => () => DateTime.UtcNow; // Unverified FC012 FC012U
    [Pure] public static int Eager(int[] xs) => xs.Sum(x => x + DateTime.UtcNow.Day); // Violation clock-read@here call:Sum lambda:lambda
    [Pure] public static int EagerPure(int[] xs) => xs.Sum(x => x * 2); // Verified
    [Pure] public static IEnumerable<Guid> Deferred(int[] xs) => xs.Select(x => Guid.NewGuid()); // Unverified FC012
    [Pure] public static int Receiver() { Func<string> f = DateTime.UtcNow.ToString; return 1; } // Violation ~FC012U clock-read@here
}

// A static initializer runs before the body. The policy trace follows it and the walk does not.
public static class Initialized
{
    static readonly Func<Guid> Stored = Guid.NewGuid;
    static readonly int Fixed = 3;
    static T Provide<T>(Func<T> f) => f();
    [Pure] public static Guid Field() => Stored(); // Unverified gap FC012 FC012U FC012U
    [Pure] public static int Beside() => Fixed; // Unverified gap FC012
    [Pure] public static int Callback() => Provide(() => 1); // Unverified gap FC012 FC012U FC012U
}
