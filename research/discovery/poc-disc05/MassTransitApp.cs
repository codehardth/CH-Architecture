using Adapters;
using MassTransit;
using System.Text.Json;
using System.Threading.Channels;

namespace Shop;

public sealed class StockConsumer(Sink sink) : IConsumer<OrderPlaced>
{
    public Task Consume(ConsumeContext<OrderPlaced> context)
    {
        sink.Capture<StockConsumer>(context.Message, context.MessageId!.Value, context.ReceiveContext.InputAddress,
            context.SourceAddress?.AbsoluteUri);
        return Task.CompletedTask;
    }
}
public sealed class ReplacementConsumer(Sink sink) : IConsumer<OrderPlaced>
{
    public Task Consume(ConsumeContext<OrderPlaced> context)
    {
        sink.Capture<ReplacementConsumer>(context.Message, context.MessageId!.Value, context.ReceiveContext.InputAddress,
            context.SourceAddress?.AbsoluteUri);
        return Task.CompletedTask;
    }
}
public sealed class AuditConsumer(Sink sink) : IConsumer<OrderPlaced>
{
    public Task Consume(ConsumeContext<OrderPlaced> context)
    {
        sink.Capture<AuditConsumer>(context.Message, context.MessageId!.Value, context.ReceiveContext.InputAddress,
            context.SourceAddress?.AbsoluteUri);
        return Task.CompletedTask;
    }
}

public sealed class MassTransitApp : IApplication
{
    private readonly List<IBusControl> _buses = [];
    private sealed record Registration(string Service, string Queue, Type Message, Type Consumer);
    private readonly List<Registration> _consumers = [];
    // Service labels belong to the composition root. The observed source URI
    // must still match this bus, including its generated endpoint.
    public string Publisher { get; private set; } = "";
    public string SenderIdentity => _buses[0].Address.AbsoluteUri;

    private sealed class ConsumerObserver(string service, IReceiveEndpointConfigurator endpoint, List<Registration> rows)
        : IConsumerConfigurationObserver
    {
        void IConsumerConfigurationObserver.ConsumerConfigured<TConsumer>(IConsumerConfigurator<TConsumer> configurator)
            { }
        void IConsumerConfigurationObserver.ConsumerMessageConfigured<TConsumer, TMessage>(IConsumerMessageConfigurator<TConsumer, TMessage> configurator) =>
            rows.Add(new(service, Names.Resource(endpoint.InputAddress), typeof(TMessage), typeof(TConsumer)));
    }

    public async Task Start(Trial trial, Uri broker, ChannelWriter<Arrival> output)
    {
        async Task Add(string service, string? queue)
        {
            var bus = Bus.Factory.CreateUsingRabbitMq(cfg =>
            {
                var factory = new RabbitMQ.Client.ConnectionFactory { Uri = broker };
                cfg.Host(factory.HostName, (ushort)factory.Port, factory.VirtualHost, h =>
                {
                    h.Username(factory.UserName);
                    h.Password(factory.Password);
                });
                cfg.Message<OrderPlaced>(m => m.SetEntityName(trial.Exchange));
                cfg.Message<OrderCancelled>(m => m.SetEntityName("cancellations"));
                if (queue == null) return;
                cfg.ReceiveEndpoint(queue, e =>
                {
                    e.Durable = !trial.Temporary;
                    e.AutoDelete = e.Exclusive = trial.Temporary;
                    var sink = new Sink(service, output);
                    e.ConnectConsumerConfigurationObserver(new ConsumerObserver(service, e, _consumers));
                    if (service == "accounting") e.Consumer(() => new AuditConsumer(sink));
                    else if (trial.Alternate) e.Consumer(() => new ReplacementConsumer(sink));
                    else e.Consumer(() => new StockConsumer(sink));
                });
            });
            _buses.Add(bus);
            await bus.StartAsync();
        }
        Publisher = trial.Sender;
        await Add(Publisher, null);
        await Add("inventory", trial.Queue);
        if (trial.Fanout) await Add("accounting", "audit");
    }

    public Route[] Routes() => Names.Contracts.Select(t =>
        _buses[0].Topology.TryGetPublishAddress(t, out var uri) ? new Route(t.FullName!, Names.Resource(uri)) :
        throw new InvalidOperationException("Unresolved address")).ToArray();

    public Listener[] Listeners()
    {
        // The bus creates a temporary response endpoint of its own. Correlate by
        // the actual input address observed during consumer configuration.
        var queues = _buses.Skip(1).SelectMany(bus =>
        {
            var probe = JsonSerializer.SerializeToElement(bus.GetProbeResult().Results);
            return probe.GetProperty("bus").GetProperty("host").GetProperty("receiveEndpoint")
                .EnumerateArray().Select(e => e.GetProperty("receiveTransport")
                    .GetProperty("topology").GetProperty("queue"));
        }).ToArray();
        return _consumers.Select(c =>
        {
            var queue = queues.Single(q => q.GetProperty("name").GetString() == c.Queue);
            return new Listener(c.Service, c.Queue, c.Message.FullName!, c.Consumer.FullName!,
                queue.GetProperty("durable").GetBoolean(), Processing.Unknown);
        }).ToArray();
    }

    public Task Publish(OrderPlaced body, CancellationToken token) => _buses[0].Publish(body, token);
    public async ValueTask DisposeAsync()
    {
        foreach (var bus in _buses) await bus.StopAsync();
    }
}
