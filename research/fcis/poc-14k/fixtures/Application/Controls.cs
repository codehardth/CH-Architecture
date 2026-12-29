namespace Shop;

public static class Controls
{
    static int rate = 3;
    public static int ReadField() { int n; n = rate; return n; }
    public static string ClockName() => nameof(DateTime.UtcNow);
    public static Guid Stamped() => Service.Stamp(default);
    public static Guid Changed() => Replace(() => Guid.Empty);
    public static Guid Cleared() => Drop(Guid.NewGuid);
    public static Guid Conditional() => Maybe(() => Guid.Empty, rate > 0);
    public static Guid Nested() => Wrap(Guid.NewGuid);
    public static Guid ByReference() => Swap(() => Guid.Empty);

    static Guid Replace(Func<Guid> f) { f = Guid.NewGuid; return f(); }
    static Guid Drop(Func<Guid> f) { f = () => Guid.Empty; return f(); }
    static Guid Maybe(Func<Guid> f, bool change) { if (change) f = Guid.NewGuid; return f(); }
    static Guid Wrap(Func<Guid> f) => Service.Provide(() => f());
    static Guid Swap(Func<Guid> f) { Set(ref f); return f(); }
    static void Set(ref Func<Guid> f) => f = Guid.NewGuid;
}
