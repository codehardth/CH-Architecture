namespace Shop;

public static class Handler
{
    public static DateTime HiddenClock() => Service.Clock();
    public static int HiddenWrite() => Service.Save();
    public static int Pure() => Service.Calculate(2);
    public static void Shell() => Service.Print();
    public static void HiddenIo() => Service.Print();
    public static Guid Fixed() => Service.Provide(() => Guid.Empty);
    public static Guid Generated() => Service.Provide(Guid.NewGuid);
    public static Guid Wrapped() => Service.Provide(() => Guid.NewGuid());
    public static Guid Captured()
    {
        int state = 0;
        return Service.Provide(() => { state++; return Guid.Empty; });
    }
    public static Guid ReadCaptured()
    {
        Guid state = Guid.Empty;
        return Service.Provide(() => state);
    }
    public static Guid Unknown(Func<Guid> supplied) => Service.Provide(supplied);
}
