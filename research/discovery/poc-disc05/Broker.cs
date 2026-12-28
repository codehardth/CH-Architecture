using Adapters;
using RabbitMQ.Client;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Topology;

namespace Shop;

public sealed class Broker : IDisposable
{
    private readonly HttpClient _http;
    private readonly ConnectionFactory _factory;
    public Broker()
    {
        var uri = new Uri(Environment.GetEnvironmentVariable("DISC05_AMQP") ?? "");
        if (uri.Host != "127.0.0.1" || uri.Scheme != "amqp" || !uri.UserInfo.Contains(':'))
            throw new ArgumentException("Use a disposable loopback broker");
        _factory = new ConnectionFactory { Uri = uri, AutomaticRecoveryEnabled = false };
        var port = int.Parse(Environment.GetEnvironmentVariable("DISC05_MANAGEMENT_PORT") ?? "");
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/api/"), Timeout = TimeSpan.FromSeconds(15)
        };
        var login = Encoding.UTF8.GetBytes($"{_factory.UserName}:{_factory.Password}");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(login));
    }

    public async Task<Observation> Isolate(Func<string, Uri, IChannel, Task<Observation>> test)
    {
        var scope = $"disc05_{Guid.NewGuid():N}";
        using var create = await _http.PutAsJsonAsync("vhosts/" + scope, new { });
        create.EnsureSuccessStatusCode();
        try
        {
            using var access = await _http.PutAsJsonAsync($"permissions/{scope}/{Uri.EscapeDataString(_factory.UserName)}",
                new { configure = ".*", write = ".*", read = ".*" });
            access.EnsureSuccessStatusCode();
            _factory.VirtualHost = scope;
            await using var connection = await _factory.CreateConnectionAsync();
            await using var channel = await connection.CreateChannelAsync();
            return await test(scope, _factory.Uri, channel);
        }
        finally
        {
            using var delete = await _http.DeleteAsync("vhosts/" + scope);
            delete.EnsureSuccessStatusCode();
        }
    }

    // Management lists include exclusive temporary queues absent from exports.
    // Keep typed binding targets. MassTransit adds an intermediate exchange.
    public async Task<Target[]> Destinations(string scope, string exchange, string key)
    {
        static string Field(JsonElement e, string name) =>
            e.GetProperty(name).GetString() ?? throw new InvalidDataException("Missing broker field");
        async Task<JsonElement[]> Read(string kind)
        {
            var rows = await _http.GetFromJsonAsync<JsonElement[]>($"{kind}/{scope}?disable_stats=true")
                ?? throw new InvalidDataException("Missing broker response");
            if (rows.Any(x => Field(x, "vhost") != scope)) throw new InvalidDataException("Wrong broker scope");
            return rows;
        }
        var queues = (await Read("queues")).Select(e => new Topology.Queue(Field(e, "name"), Field(e, "type"),
            e.GetProperty("durable").GetBoolean(), e.GetProperty("auto_delete").GetBoolean(), null, null)).ToArray();
        var exchanges = (await Read("exchanges")).Select(e => new Exchange(Field(e, "name"), Field(e, "type"),
            e.GetProperty("durable").GetBoolean(), e.GetProperty("auto_delete").GetBoolean(),
            e.GetProperty("internal").GetBoolean())).ToArray();
        var bindings = (await Read("bindings")).Where(b => Field(b, "source") != "").Select(b =>
            new Binding(Field(b, "source"), Field(b, "destination_type"), Field(b, "destination"),
                Field(b, "routing_key"))).ToArray();
        var topology = new Inventory(scope, exchanges, queues, bindings, [], []);
        if (exchanges.Single(x => x.Name == exchange).Type != "fanout")
            throw new InvalidDataException("Expected a fanout publication");
        return Routing.Destinations(topology, exchange, key)
            .Select(q => new Target(q, queues.Single(x => x.Name == q).Durable)).ToArray();
    }

    // Bind a separate queue after topology discovery. It witnesses the published
    // bytes and actual exchange without involving either framework's consumer.
    public static async Task<(Route Route, string Key)> Witness(IChannel channel, string exchange,
        OrderPlaced message, IApplication app, CancellationToken token)
    {
        var tap = await channel.QueueDeclareAsync(cancellationToken: token);
        await channel.QueueBindAsync(tap.QueueName, exchange, "", cancellationToken: token);
        await app.Publish(message, token);
        BasicGetResult? copy;
        while ((copy = await channel.BasicGetAsync(tap.QueueName, false, token)) == null)
            await Task.Delay(20, token);
        using var doc = JsonDocument.Parse(copy.Body);
        var payload = doc.RootElement;
        if (payload.TryGetProperty("message", out var inner)) payload = inner;
        if (payload.EnumerateObject().Single(p => p.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
            .Value.GetGuid() != message.Id || copy.Redelivered)
            throw new InvalidDataException("Publication does not match the probe");
        await channel.BasicAckAsync(copy.DeliveryTag, false, token);
        await channel.QueueDeleteAsync(tap.QueueName, ifUnused: true, ifEmpty: true, cancellationToken: token);
        return (new(message.GetType().FullName!, copy.Exchange), copy.RoutingKey);
    }

    public void Dispose() => _http.Dispose();
}
