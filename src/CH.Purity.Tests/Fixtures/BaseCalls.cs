// The comment after a line lists every finding on it. A line without a comment has none.
using System.Collections.ObjectModel;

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
    public partial PartialConstructor(); // FC012 System.Random.Random()
    public partial PartialConstructor() { }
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
public class Plain { public Plain() { } }
public record Quote(int Price);
public sealed record Discounted(int Price) : Quote(Price);
public struct Point { public Point() { } }
public static class Holder { }
public interface IRule { }
