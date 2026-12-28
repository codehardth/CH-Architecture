using Adapters;
using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Threading.Channels;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;
using Wolverine.RabbitMQ.Internal;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace Shop;

public sealed class StockHandler
{
    public static void Handle(OrderPlaced order, Envelope envelope, Sink sink) =>
        sink.Capture<StockHandler>(order, envelope.Id, envelope.Destination!, envelope.Source);
}
public sealed class ReplacementHandler
{
    public static void Handle(OrderPlaced order, Envelope envelope, Sink sink) =>
        sink.Capture<ReplacementHandler>(order, envelope.Id, envelope.Destination!, envelope.Source);
}
public sealed class AuditHandler
{
    public static void Handle(OrderPlaced order, Envelope envelope, Sink sink) =>
        sink.Capture<AuditHandler>(order, envelope.Id, envelope.Destination!, envelope.Source);
}

public sealed class WolverineApp : IApplication
{
    private readonly List<IHost> _hosts = [];
    private static IWolverineRuntime Runtime(IHost host) => host.Services.GetRequiredService<IWolverineRuntime>();
    public string Publisher => Runtime(_hosts[0]).Options.ServiceName;

    public string SenderIdentity => Publisher;

    public async Task Start(Trial trial, Uri broker, ChannelWriter<Arrival> output, string database, string schema)
    {
        async Task Add(string name, string? queue, Type? handler)
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            builder.Services.AddSingleton(new Sink(name, output));
            if (handler != null && trial.UsesDatabase) builder.Services.AddResourceSetupOnStartup();
            builder.UseWolverine(o =>
            {
                o.ServiceName = name;
                o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
                o.Discovery.DisableConventionalDiscovery();
                var transport = o.UseRabbitMq(broker).AutoProvision().DisableDeadLetterQueueing();
                if (handler == null)
                {
                    o.PublishMessage<OrderPlaced>().ToRabbitExchange(trial.Exchange).SendInline();
                    o.PublishMessage<OrderCancelled>().ToRabbitExchange("cancellations").SendInline();
                    return;
                }
                o.Discovery.IncludeType(handler);
                transport.BindExchange(trial.Exchange, ExchangeType.Fanout).ToQueue(queue!);
                var listen = o.ListenToRabbitQueue(queue!, q =>
                {
                    q.IsDurable = !trial.Temporary;
                    q.AutoDelete = q.IsExclusive = trial.Temporary;
                });
                if (trial.UsesDatabase)
                {
                    o.PersistMessagesWithPostgresql(database, schema);
                    o.Durability.Mode = DurabilityMode.Solo;
                    o.Durability.KeepAfterMessageHandling = TimeSpan.FromMinutes(5);
                }
                if (trial.Mode == Processing.Durable) listen.UseDurableInbox();
                else if (trial.Mode == Processing.Inline) listen.ProcessInline();
                else listen.BufferedInMemory();
            });
            var host = builder.Build();
            _hosts.Add(host);
            await host.StartAsync();
        }
        await Add(trial.Sender, null, null);
        await Add("inventory", trial.Queue, trial.Alternate ? typeof(ReplacementHandler) : typeof(StockHandler));
        if (trial.Fanout) await Add("accounting", "audit", typeof(AuditHandler));
    }

    public Route[] Routes()
    {
        var runtime = Runtime(_hosts[0]);
        return Names.Contracts.SelectMany(type => Routes(runtime, type)).ToArray();
    }

    // Queues, routing keys and local queues also end in a plain name. Never report one as an exchange.
    private static Route[] Routes(IWolverineRuntime runtime, Type type) => runtime.RoutingFor(type).Routes.Select(route =>
    {
        var address = route.Describe().Endpoint;
        return runtime.Options.Transports.AllEndpoints().Single(e => e.Uri == address) is RabbitMqExchange exchange
            ? new Route(type.FullName!, exchange.ExchangeName)
            : throw new NotSupportedException("Only exchange routes are supported");
    }).ToArray();

    public static async Task RejectOtherRoutes(Uri broker)
    {
        Action<WolverineOptions>[] others = [
            o => o.PublishMessage<OrderCancelled>().ToRabbitQueue("cancellations"),
            o => o.PublishMessage<OrderCancelled>().ToRabbitRoutingKey("orders", "cancellations"),
            o => o.PublishMessage<OrderCancelled>().ToLocalQueue("cancellations")
        ];
        foreach (var configure in others)
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            builder.UseWolverine(o =>
            {
                o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
                o.Discovery.DisableConventionalDiscovery();
                o.UseRabbitMq(broker).AutoProvision();
                configure(o);
            });
            using var host = builder.Build();
            await host.StartAsync();
            var rejected = false;
            try { Routes(Runtime(host), typeof(OrderCancelled)); }
            catch (NotSupportedException) { rejected = true; }
            await host.StopAsync();
            if (!rejected) throw new InvalidOperationException("Another route type was reported as an exchange");
        }
    }

    public Listener[] Listeners()
    {
        var rows = new List<Listener>();
        foreach (var host in _hosts.Skip(1))
        {
            var options = Runtime(host).Options;
            var endpoint = options.Transports.AllEndpoints().Single(e => e.IsListener && e is IRabbitMqQueue &&
                e.Role == EndpointRole.Application);
            var queue = (IRabbitMqQueue)endpoint;
            var graph = host.Services.GetRequiredService<HandlerGraph>();
            foreach (var chain in graph.Chains.Where(c => Names.Contracts.Contains(c.MessageType)))
            foreach (var call in chain.HandlerCalls())
                rows.Add(new(options.ServiceName, queue.QueueName, chain.MessageType.FullName!,
                    call.Method.DeclaringType!.FullName!, queue.IsDurable, endpoint.Mode switch
                    {
                        EndpointMode.Inline => Processing.Inline,
                        EndpointMode.BufferedInMemory => Processing.BufferedInMemory,
                        EndpointMode.Durable => Processing.Durable,
                        _ => Processing.Unknown
                    }));
        }
        return rows.ToArray();
    }

    public async Task Publish(OrderPlaced body, CancellationToken token) =>
        await _hosts[0].Services.GetRequiredService<IMessageBus>().PublishAsync(body);

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts)
            try { await host.StopAsync(); }
            finally { host.Dispose(); }
    }
}
