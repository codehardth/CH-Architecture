using RabbitMQ.Client;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

public sealed record Wire(Guid MessageId, Signal Body, string Source, string RoutingKey);

public sealed class Broker(IChannel channel, string prefix, string exchange, string tap, HttpClient http, string vhost)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static HttpClient Management(ConnectionFactory factory, int port)
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new UriBuilder("http", factory.HostName, port).Uri,
            Timeout = TimeSpan.FromSeconds(10)
        };
        var login = Encoding.UTF8.GetBytes($"{factory.UserName}:{factory.Password}");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(login));
        return http;
    }

    public string LocalName(string full) => full.StartsWith(prefix, StringComparison.Ordinal)
        ? full[prefix.Length..] : throw new InvalidOperationException($"Unknown destination {full}");

    public async Task<Binding[]> Bindings()
    {
        var path = $"api/exchanges/{Uri.EscapeDataString(vhost)}/{exchange}/bindings/source";
        using var data = JsonDocument.Parse(await http.GetStringAsync(path));
        var bindings = new List<Binding>();
        var witnesses = 0;
        foreach (var item in data.RootElement.EnumerateArray())
        {
            if (item.GetProperty("source").GetString() != exchange ||
                item.GetProperty("destination_type").GetString() != "queue" ||
                item.GetProperty("arguments").EnumerateObject().Any())
                throw new InvalidOperationException("Unsupported or incomplete routing evidence");
            var target = item.GetProperty("destination").GetString()!;
            var pattern = item.GetProperty("routing_key").GetString()!;
            if (target == tap && pattern == "#") witnesses++;
            else bindings.Add(new Binding(LocalName(target), pattern));
        }
        if (witnesses != 1) throw new InvalidOperationException("Missing or duplicate observation binding");
        return bindings.OrderBy(b => b.Queue, StringComparer.Ordinal)
            .ThenBy(b => b.Pattern, StringComparer.Ordinal).ToArray();
    }

    private Wire Read(BasicGetResult item)
    {
        var props = item.BasicProperties;
        if (item.Exchange != exchange || item.Redelivered ||
            !Guid.TryParse(props.MessageId, out var id) || id == Guid.Empty ||
            props.Headers?["source"] is not byte[] { Length: > 0 } source)
            throw new InvalidOperationException("Missing or inconsistent publication metadata");
        var body = JsonSerializer.Deserialize<Signal>(item.Body.Span, Json) ?? throw new InvalidOperationException();
        return new Wire(id, body, Encoding.UTF8.GetString(source), item.RoutingKey);
    }

    // The observation queue also receives copies when there are no business subscribers.
    public async Task<Wire> Publication(CancellationToken token)
    {
        while (true)
        {
            var item = await channel.BasicGetAsync(tap, true, token);
            if (item != null) return Read(item);
            await Task.Delay(15, token);
        }
    }

    public async Task<Wire[]> Retained(string queue, CancellationToken token)
    {
        var items = new List<Wire>();
        while (await channel.BasicGetAsync(prefix + queue, true, token) is { } item)
            items.Add(Read(item));
        return items.ToArray();
    }

    public async Task Fence(string queue, Guid id, CancellationToken token)
    {
        var props = new BasicProperties
        {
            ContentType = "application/json", MessageId = id.ToString(),
            Headers = new Dictionary<string, object?> { ["id"] = id.ToString() }
        };
        // Use the default exchange to avoid adding any probe-only business bindings.
        await channel.BasicPublishAsync("", prefix + queue, true, props,
            JsonSerializer.SerializeToUtf8Bytes(new Signal(id, "Fence"), Json), token);
    }
}
