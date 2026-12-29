// The comment after a line lists every finding on it. A line without a comment has none.
using System.Collections.ObjectModel;

using Dice = System.Random;

namespace BaseCalls;

public class Written : Random { public Written() { } } // FC012 System.Random.Random()
public class Omitted : Random { } // FC012 System.Random.Random()
public class PrimaryOnly(int sides) : Random { public int Sides => sides; } // FC012 System.Random.Random()
public class PrimaryArgument(int seed) : Random(seed) { } // FC012 System.Random.Random(int)
public class Named : Random { public Named() : base() { } } // FC012 System.Random.Random()
public class Chained : Random
{
    public Chained() : this(1) { }
    public Chained(int seed) : base(seed) { } // FC012 System.Random.Random(int)
    public Chained(string name) { } // FC012 System.Random.Random()
    static Chained() { }
}
public partial class Parts : Random { }
public partial class Parts { public Parts() { } } // FC012 System.Random.Random()
public partial class PartialConstructor : Random
{
    public partial PartialConstructor();
    public partial PartialConstructor() { } // FC012 System.Random.Random()
    public partial PartialConstructor(int seed);
    public partial PartialConstructor(int seed) : base(seed) { } // FC012 System.Random.Random(int)
}
public abstract class Hidden : TimeProvider { } // FC012 System.TimeProvider.TimeProvider()
public class Unknown : Collection<int> { } // FC012U System.Collections.ObjectModel.Collection<int>.Collection()
public class Failed : HttpRequestException { } // FC012 System.Net.Http.HttpRequestException.HttpRequestException()

public class Clock { public DateTime At; public Clock() { At = DateTime.UtcNow; } } // FC012 System.DateTime.UtcNow
public class FromSource : Clock { public FromSource() { } }
public class Marker : Attribute { }
public class NamedMarker : Attribute { public NamedMarker() : base() { } }
public class Raised : EventArgs { public Raised() { } }
public class Rejected : Exception { public Rejected() { } }
public class Items : List<int> { }
public class WrittenItems : List<int> { public WrittenItems() { } }
public class NamedItems : List<int> { public NamedItems() : base() { } }
public partial class Later : IComparable { public int CompareTo(object? other) => 0; }
public partial class Later : Random { } // FC012 System.Random.Random()
public class Cookies { public Cookies(params System.Net.CookieCollection all) { } }
public class CookiesBody : Cookies { public CookiesBody() { } } // FC012U BaseCalls.Cookies.Cookies(params System.Net.CookieCollection)
public class CookiesOmitted : Cookies { } // FC012U BaseCalls.Cookies.Cookies(params System.Net.CookieCollection)
public class Words { public Words(params string[] all) { } public Words(int x, params ReadOnlySpan<int> all) { } }
public class WordsBody : Words { public WordsBody() { } }
public partial class Aliased { }
public partial class Aliased : Dice { } // FC012 System.Random.Random()
public class Outer<T> { public class Inner : TimeProvider { public Inner() => _ = 1; } } // FC012 System.TimeProvider.TimeProvider()
public class Plain { public Plain() { } }
public record Quote(int Price) { protected Quote() : this(1) { } }
public sealed record Discounted(int Price) : Quote(Price);
public struct Point { public Point() { } }
public static class Holder { }
public interface IRule { }
