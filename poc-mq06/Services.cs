using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Threading.Channels;
using Wolverine;
using Wolverine.RabbitMQ;

public sealed record Signal(Guid Key, string Event);
public sealed record Arrival(Guid MessageId, Signal Body, string Queue, string Service, string? Source);
public sealed record ListenerIdentity(string Name, ChannelWriter<Arrival> Output);

public sealed class ProbeHandler
{
    public static void Handle(Signal body, Envelope envelope, ListenerIdentity listener)
    {
        var queue = envelope.Destination?.AbsolutePath.TrimStart('/') ?? "";
        listener.Output.TryWrite(new Arrival(envelope.Id, body, queue, listener.Name, envelope.Source));
    }
}

public sealed class Services : IAsyncDisposable
{
    private readonly Dictionary<string, IHost> _hosts = new();
    private readonly Channel<Arrival> _arrivals = Channel.CreateUnbounded<Arrival>();

    public async Task Start(Uri uri, string exchange, string queue, string service)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(new ListenerIdentity(service, _arrivals.Writer));
        builder.UseWolverine(o =>
        {
            o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
            o.Discovery.DisableConventionalDiscovery().IncludeType<ProbeHandler>();
            o.ServiceName = service;
            o.UseRabbitMq(uri).DisableDeadLetterQueueing();
            o.ListenToRabbitQueue(queue).DefaultIncomingMessage<Signal>().ProcessInline().PreFetchCount(1);
            o.PublishMessage<Signal>().ToRabbitTopics(exchange).SendInline();
        });
        var host = builder.Build();
        _hosts.Add(service, host);
        await host.StartAsync();
    }

    public async Task Send(Send send, Signal body)
    {
        var bus = _hosts[send.Service].Services.GetRequiredService<IMessageBus>();
        await bus.BroadcastToTopicAsync(send.Key, body);
    }

    public ValueTask<Arrival> Next(CancellationToken token) => _arrivals.Reader.ReadAsync(token);

    // Call after the last case. Disposal must not check this, or it would hide the error that ended a failed run.
    public async Task StopAndVerifyDrained()
    {
        await DisposeAsync();
        if (_arrivals.Reader.TryPeek(out _))
            throw new InvalidOperationException("Late or unattributed handler receipt");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var (name, host) in _hosts.ToArray())
        {
            _hosts.Remove(name);
            await host.StopAsync();
            host.Dispose();
        }
    }
}
