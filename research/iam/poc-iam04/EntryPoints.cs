using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Grants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Probes;
using Wolverine;
using Parity;

namespace Orders;

public sealed record Command(Guid Id, string Operation, string ClaimedPermission);
public sealed record Reply(int Status);
public sealed record Context(string Operation, string Policy, Prediction Identity);

public sealed class Harness
{
    // Only the test dispatcher can bind a verified identity to a single operation.
    private readonly ConcurrentDictionary<Guid, Context> pending = new();
    private readonly ConcurrentDictionary<(Guid, string), int> calls = new();

    public void Bind(Guid id, Context grant)
    {
        if (!pending.TryAdd(id, grant)) throw new InvalidOperationException();
    }

    public Context? Take(Command cmd) =>
        pending.TryRemove(cmd.Id, out var item) && item.Operation == cmd.Operation ? item : null;

    public void Execute(Guid id, string operation) => calls.AddOrUpdate((id, operation), 1, (_, n) => n + 1);
    public Receipt Observe(Guid id, string operation, int status)
    {
        if (calls.Keys.Any(k => k.Item1 == id && k.Item2 != operation))
            throw new InvalidDataException("Wrong operation");
        return new(status, calls.GetValueOrDefault((id, operation)));
    }
}

public static class OrderHandler
{
    public static Reply Handle(Command cmd, Harness app)
    {
        var context = app.Take(cmd);
        if (context?.Identity.Accepted != true) return new(401);
        var grants = context.Identity.Permissions;
        var allowed = context.Policy switch
        {
            "Required" => grants.Contains(cmd.Operation),
            "Both" => grants.Contains("order.read") && grants.Contains("order.write"),
            "Login" => true, // Deliberate weak policy in the test harness.
            _ => false
        };
        if (!allowed) return new(403);
        app.Execute(cmd.Id, cmd.Operation);
        return new(204);
    }
}

public sealed class EntryPoints(WebApplication host, Harness harness) : IAsyncDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { BaseAddress = new Uri(host.Urls.Single()) };
    private readonly IMessageBus bus = host.Services.GetRequiredService<IMessageBus>();

    public static async Task<EntryPoints> Start(Packet input)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var harness = new Harness();
        builder.Services.AddSingleton(harness);
        builder.UseWolverine(options =>
        {
            options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
            options.Discovery.DisableConventionalDiscovery().IncludeType(typeof(OrderHandler));
        });
        builder.Services.AddAuthentication("Bearer").AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = input.Parameters();
        });
        var policies = builder.Services.AddAuthorizationBuilder();
        policies.AddPolicy("Login", p => p.RequireAuthenticatedUser());
        foreach (var action in new[] { "order.read", "order.write" })
            policies.AddPolicy(action, p => p.RequireAuthenticatedUser().RequireClaim("permission", action));
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        foreach (var prefix in new[] { "/api", "/control" })
        foreach (var (verb, action) in new[] { ("GET", "order.read"), ("POST", "order.write") })
            app.MapMethods(prefix + "/orders", [verb], (Guid id) =>
            {
                harness.Execute(id, action);
                return Results.NoContent();
            }).RequireAuthorization(prefix == "/api" ? action : "Login");
        await app.StartAsync();
        return new(app, harness);
    }

    public async Task<Receipt> Api(string? token, string operation, string policy)
    {
        var id = Guid.NewGuid();
        var prefix = policy == "Required" ? "/api" : "/control";
        var verb = operation == "order.read" ? HttpMethod.Get : HttpMethod.Post;
        using var request = new HttpRequestMessage(verb, $"{prefix}/orders?id={id}");
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request);
        return harness.Observe(id, operation, (int)response.StatusCode);
    }

    public async Task<Receipt> Worker(Prediction identity, string operation, string policy)
    {
        var id = Guid.NewGuid();
        harness.Bind(id, new(operation, policy, identity));
        var reply = await bus.InvokeAsync<Reply>(new Command(id, operation, operation));
        return harness.Observe(id, operation, reply.Status);
    }

    public async Task Controls(Prediction allowed, Prediction reader)
    {
        // The body names a permission this caller holds. The operation still needs one it lacks.
        var claim = new Command(Guid.NewGuid(), "order.write", "order.read");
        harness.Bind(claim.Id, new(claim.Operation, "Required", reader));
        var denied = await bus.InvokeAsync<Reply>(claim);
        if (harness.Observe(claim.Id, claim.Operation, denied.Status) != new Receipt(403, 0))
            throw new InvalidDataException("Permission taken from the command");
        var id = Guid.NewGuid();
        harness.Bind(id, new("order.read", "Required", allowed));
        foreach (var op in new[] { "order.write", "order.read" })
        {
            var reply = await bus.InvokeAsync<Reply>(new Command(id, op, op));
            if (harness.Observe(id, op, reply.Status) != new Receipt(401, 0))
                throw new InvalidDataException("Unbound or mismatched context");
        }
        var once = new Command(Guid.NewGuid(), "order.read", "order.write");
        harness.Bind(once.Id, new(once.Operation, "Required", allowed));
        foreach (var expected in new[] { 204, 401 })
        {
            var reply = await bus.InvokeAsync<Reply>(once);
            if (harness.Observe(once.Id, once.Operation, reply.Status) != new Receipt(expected, 1))
                throw new InvalidDataException("Repeated dispatch");
        }
    }

    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        await host.StopAsync();
        await host.DisposeAsync();
    }
}
