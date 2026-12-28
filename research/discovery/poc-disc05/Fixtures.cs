using Adapters;
using System.Threading.Channels;

namespace Shop;

public sealed record OrderPlaced(Guid Id);
public sealed record OrderCancelled(Guid Id);

public sealed record Trial(string Name, string Exchange = "orders", string Queue = "stock", string Sender = "checkout",
    bool Alternate = false, bool Fanout = false, bool Temporary = false, Processing Mode = Processing.Inline, bool Storage = false)
{
    // Storage alone separates the database setup from the listener setting that uses it.
    public bool UsesDatabase => Storage || Mode == Processing.Durable;
    public static readonly Trial[] Common = [
        new("baseline"), new("changed publisher", Sender: "backoffice"), new("moved queue", Queue: "warehouse"), new("moved exchange", Exchange: "sales"),
        new("replaced handler", Alternate: true), new("fanout", Fanout: true), new("temporary queue", Temporary: true)
    ];
    public static readonly Trial[] WolverineOnly = [
        new("buffered", Mode: Processing.BufferedInMemory), new("persistent inbox", Mode: Processing.Durable),
        new("storage without inbox", Storage: true)
    ];
}

public sealed record Arrival(Guid Probe, Guid Message, string Source, Receipt Receipt);
public sealed record Sink(string Service, ChannelWriter<Arrival> Writer)
{
    public void Capture<T>(OrderPlaced body, Guid messageId, Uri address, string? source)
    {
        if (string.IsNullOrWhiteSpace(source) || messageId == Guid.Empty || !Writer.TryWrite(new(body.Id, messageId, source,
            new(Service, Names.Resource(address), typeof(T).FullName!, body.GetType().FullName!))))
            throw new InvalidOperationException("Invalid receipt");
    }
}

public static class Names
{
    public static readonly Type[] Contracts = [typeof(OrderPlaced), typeof(OrderCancelled)];
    public static string Resource(Uri address) => Uri.UnescapeDataString(address.Segments.Last());
}

public interface IApplication : IAsyncDisposable
{
    string Publisher { get; }
    string SenderIdentity { get; }
    Route[] Routes();
    Listener[] Listeners();
    Task Publish(OrderPlaced body, CancellationToken token);
}
