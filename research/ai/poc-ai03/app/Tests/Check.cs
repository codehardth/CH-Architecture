using Shop.Shell;

public static class Check
{
    public static void That(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Failed: " + name);
    }

    // A host whose every effect is fixed, so a result can depend on nothing else.
    public static Host Fixed(DateTime? now = null, Guid? id = null, double draw = 0,
        Func<string, string?>? setting = null, Action<string>? write = null) =>
        new(() => now ?? new DateTime(2030, 1, 10, 0, 0, 0, DateTimeKind.Utc), () => id ?? Guid.Empty,
            () => draw, setting ?? (_ => null), write ?? (_ => { }));
}
