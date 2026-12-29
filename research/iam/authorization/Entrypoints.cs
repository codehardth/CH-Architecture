using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Channels;
using Access;
using JasperFx.Resources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.RabbitMQ;

namespace Study;

public sealed class OrderHandler
{
    public static async Task Handle(Dispatch message, Envelope envelope, Receiver receiver)
    {
        if (envelope.Destination?.Scheme != "rabbitmq" ||
            envelope.Destination.AbsolutePath.TrimStart('/') != receiver.Queue)
            throw new InvalidDataException("Expected transport delivery");
        var reply = await receiver.Store.Apply(message.Target, null, message.Ticket);
        await receiver.Results.Writer.WriteAsync((message.Ticket, reply));
    }
}

// Only the observation channel is shared in memory. The worker has no caller registry.
public sealed record Receiver(string Queue, Store Store)
{
    public Channel<(Guid Ticket, Reply Reply)> Results { get; } = Channel.CreateUnbounded<(Guid, Reply)>();
}

public sealed class Entrypoints(WebApplication app, Receiver receiver, Input input) : IAsyncDisposable
{
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { BaseAddress = new Uri(app.Urls.Single()) };

    public static async Task<Entrypoints> Start(Store store, Input input, Uri amqp, string queue)
    {
        var receiver = new Receiver(queue, store);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole().SetMinimumLevel(LogLevel.Error);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(receiver);
        builder.Services.AddResourceSetupOnStartup();
        builder.UseWolverine(o =>
        {
            o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
            o.Discovery.DisableConventionalDiscovery().IncludeType<OrderHandler>();
            o.UseRabbitMq(amqp).AutoProvision().DisableDeadLetterQueueing();
            o.ListenToRabbitQueue(queue).PreFetchCount(1).ProcessInline();
            o.PublishMessage<Dispatch>().ToRabbitQueue(queue);
        });
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = input.Validation();
        });
        builder.Services.AddAuthorization();
        var host = builder.Build();
        host.UseAuthentication();
        host.UseAuthorization();
        // Negative controls exist only on separate loopback fixture routes.
        foreach (var guard in Enum.GetValues<Guard>())
        {
            host.MapMethods("/" + guard + "/{tenant}/orders/{id:int}", ["GET", "POST"],
                async (HttpContext ctx, string tenant, int id) =>
                {
                    var headers = ctx.Request.Headers;
                    var action = ctx.Request.Method == "GET" ? "read" : "write";
                    var target = new Target(tenant, id, action,
                        headers.TryGetValue("X-Tenant", out var value) ? value.ToString() : null);
                    var caller = Input.Extract((System.Security.Claims.ClaimsIdentity)ctx.User.Identity!);
                    var reply = await store.Apply(target, new(caller, target, guard), null);
                    return Results.Json(reply, statusCode: reply.Status);
                }).RequireAuthorization();
        }
        await host.StartAsync();
        var routes = ((IEndpointRouteBuilder)host).DataSources.SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>().Where(e => e.RoutePattern.RawText?.StartsWith("/Full/", StringComparison.Ordinal) == true)
            .ToArray();
        var methods = routes.SelectMany(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods)
            .Order(StringComparer.Ordinal);
        if (!methods.SequenceEqual(new[] { "GET", "POST" }) || routes.Any(e =>
            e.Metadata.GetMetadata<IAuthorizeData>() == null || e.Metadata.GetMetadata<IAllowAnonymous>() != null))
            throw new InvalidDataException("Unexpected endpoint metadata");
        return new(host, receiver, input);
    }

    public async Task<Reply> Http(Run run)
    {
        var c = run.Trial;
        using var req = new HttpRequestMessage(c.Action == "read" ? HttpMethod.Get : HttpMethod.Post,
            $"/{run.Guard}/{c.Tenant}/orders/{c.Id}");
        if (c.Who != "absent") req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", input.Tokens[c.Who]);
        if (c.Declared != null) req.Headers.Add("X-Tenant", c.Declared);
        req.Headers.Add("X-Owner", c.Who);
        req.Headers.Add("X-Client", "inventory");
        using var result = await client.SendAsync(req);
        if ((int)result.StatusCode == 401) return new(401, "Unauthenticated");
        var reply = await result.Content.ReadFromJsonAsync<Reply>() ?? throw new InvalidDataException();
        if (reply.Status != (int)result.StatusCode) throw new InvalidDataException("HTTP status mismatch");
        return reply;
    }

    public async Task<Guid> Bind(Run run) => await receiver.Store.Bind(
        new(await input.Verify(run.Trial.Who), run.Trial.Target, run.Guard));

    public async Task<Reply> Send(Guid id, Target target, string owner)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        await bus.SendAsync(new Dispatch(id, target, owner, "inventory"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var observed = await receiver.Results.Reader.ReadAsync(timeout.Token);
        if (observed.Ticket != id) throw new InvalidDataException("Unexpected receipt");
        return observed.Reply;
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
    }
}
