namespace Domain
{
    public interface IShared { }
    public sealed class Shadow : IShared { }
}

namespace Elsewhere
{
    public interface ICustom { }
    public sealed class Foreign : ICustom { }
    public abstract class Unrelated<T> { }
    public sealed class Different : Unrelated<int> { }
}
