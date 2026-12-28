using RabbitMQ.Client;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

// Count consumer acknowledgements independently from the publisher confirms on BasicPublish.
public sealed class Broker : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _path;

    public Broker(ConnectionFactory factory, int managementPort)
    {
        var address = new UriBuilder("http", factory.HostName, managementPort).Uri;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = address };
        var credentials = Encoding.UTF8.GetBytes($"{factory.UserName}:{factory.Password}");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
        _path = $"api/queues/{Uri.EscapeDataString(factory.VirtualHost)}";
    }

    // Statistics are sampled asynchronously. Never interpret a missing counter as zero.
    public async Task<Dictionary<string, Counters>> WaitFor(Probe[] probes,
        Func<Probe, Counters, bool> ready, string phase)
    {
        var pending = probes.ToDictionary(p => p.Queue);
        var samples = new Dictionary<string, Counters>();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            while (pending.Count > 0)
            {
                using var data = JsonDocument.Parse(await _http.GetStringAsync(_path, limit.Token));
                foreach (var q in data.RootElement.EnumerateArray())
                {
                    var name = q.GetProperty("name").GetString()!;
                    if (!pending.TryGetValue(name, out var probe) ||
                        !q.TryGetProperty("message_stats", out var stats) ||
                        !stats.TryGetProperty("deliver", out var delivered) ||
                        !stats.TryGetProperty("ack", out var ack) ||
                        !stats.TryGetProperty("redeliver", out var redelivered) ||
                        !q.TryGetProperty("messages_unacknowledged", out var unacked) ||
                        !q.TryGetProperty("messages_ready", out var available)) continue;

                    var sample = new Counters(delivered.GetInt32(), ack.GetInt32(), unacked.GetInt32(),
                        available.GetInt32(), redelivered.GetInt32());
                    samples[name] = sample;
                    if (ready(probe, sample)) pending.Remove(name);
                }
                if (pending.Count != 0) await Task.Delay(250, limit.Token);
            }
            return samples;
        }
        catch (OperationCanceledException e) when (limit.IsCancellationRequested)
        {
            var details = pending.Values.Select(p => $"{p.Case.Name} {samples.GetValueOrDefault(p.Queue)}");
            throw new TimeoutException($"Missing broker evidence at {phase}: {string.Join(", ", details)}", e);
        }
    }

    public static Task Publish(IChannel channel, Probe probe)
    {
        var props = new BasicProperties
        {
            ContentType = "application/json", MessageId = probe.Id.ToString(), Persistent = true,
            Headers = new Dictionary<string, object?> { ["id"] = probe.Id.ToString() }
        };
        return channel.BasicPublishAsync("", probe.Queue, true, props,
            JsonSerializer.SerializeToUtf8Bytes(new Reserve(probe.Index))).AsTask();
    }

    public static async Task RequeueOnce(IChannel channel, Probe p)
    {
        await channel.QueueDeclareAsync(p.Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "classic" });
        await Publish(channel, p);
        var first = await channel.BasicGetAsync(p.Queue, autoAck: false);
        if (first == null || first.Redelivered || first.BasicProperties.MessageId != p.Id.ToString())
            throw new InvalidOperationException("Unexpected initial delivery for requeue");
        await channel.BasicNackAsync(first.DeliveryTag, multiple: false, requeue: true);
    }

    // Inspect RabbitMQ dead letters while the host is stopped. Match the original ID, payload and source queue.
    // The value is true when the broker moved a rejected delivery and false when Wolverine published a copy.
    public static async Task<Dictionary<Guid, bool>> ReadLetters(IChannel channel, string queue, Dictionary<Guid, Probe> byId)
    {
        var result = new Dictionary<Guid, bool>();
        while (await channel.BasicGetAsync(queue, autoAck: false) is { } item)
        {
            var props = item.BasicProperties;
            if (!Guid.TryParse(props.MessageId, out var id) || !byId.TryGetValue(id, out var p) ||
                JsonSerializer.Deserialize<Reserve>(item.Body.Span)?.Units != p.Index ||
                props.Headers is not { } headers ||
                !(headers.ContainsKey("x-death") ? IsRejection(headers, p) : IsCopy(headers, p)) ||
                !result.TryAdd(id, headers.ContainsKey("x-death")))
                throw new InvalidOperationException($"Unmatched or repeated RabbitMQ dead letter {props.MessageId}");
            await channel.BasicAckAsync(item.DeliveryTag, multiple: false);
        }
        return result;
    }

    private static bool IsRejection(IDictionary<string, object?> headers, Probe p) =>
        headers["x-death"] is IList<object?> { Count: 1 } deaths &&
        deaths[0] is IDictionary<string, object?> death &&
        Text(death, "reason") == "rejected" && Text(death, "queue") == p.Queue &&
        Convert.ToInt64(death["count"]) == 1;

    private static bool IsCopy(IDictionary<string, object?> headers, Probe p) =>
        Text(headers, "exception-type") == Evidence.ExpectedException(p.Case.Fault) &&
        Text(headers, "original-destination") == $"rabbitmq://queue/{p.Queue}";

    private static string? Text(IDictionary<string, object?> table, string key) =>
        table.TryGetValue(key, out var value) && value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : null;

    public void Dispose() => _http.Dispose();
}
