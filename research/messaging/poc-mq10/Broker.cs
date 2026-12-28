using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Recovery;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

public sealed class Broker(Settings settings, Scenario[] cases)
{
    public async Task Publish(IChannel channel, Scenario c, Delivery delivery, Reserve body)
    {
        var id = c.Id(delivery).ToString();
        var props = new BasicProperties
        {
            ContentType = "application/json", Persistent = true, MessageId = id,
            Headers = new Dictionary<string, object?> { ["id"] = id }
        };
        await channel.BasicPublishAsync("", c.Queue(settings.Schema), true, props,
            JsonSerializer.SerializeToUtf8Bytes(body));
    }

    public async Task<int[]> Stopped(IChannel channel)
    {
        var counts = new List<int>();
        foreach (var c in cases)
        {
            var queue = await channel.QueueDeclarePassiveAsync(c.Queue(settings.Schema));
            if (queue.ConsumerCount != 0) throw new InvalidOperationException("Listener still present");
            counts.Add(checked((int)queue.MessageCount));
        }
        return counts.ToArray();
    }

    public async Task<BrokerState[]> Observe(int[] expected, bool parked)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var factory = settings.Factory;
        var login = Encoding.UTF8.GetBytes($"{factory.UserName}:{factory.Password}");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(login));
        var url = $"http://127.0.0.1:{settings.Port}/api/queues/{Uri.EscapeDataString(factory.VirtualHost)}";
        var pending = cases.ToDictionary(c => c.Queue(settings.Schema));
        var observed = new BrokerState[cases.Length];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            while (pending.Count != 0)
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync(url, deadline.Token));
                foreach (var row in doc.RootElement.EnumerateArray())
                {
                    var name = row.GetProperty("name").GetString()!;
                    if (!pending.TryGetValue(name, out var c) ||
                        !row.TryGetProperty("message_stats", out var stats) ||
                        !stats.TryGetProperty("deliver", out var deliveries) ||
                        !stats.TryGetProperty("ack", out var acks) ||
                        !stats.TryGetProperty("redeliver", out var redelivered) ||
                        !row.TryGetProperty("messages_ready", out var ready) ||
                        !row.TryGetProperty("messages_unacknowledged", out var outstanding)) continue;
                    var i = c.Slot - 1;
                    var s = new BrokerState(deliveries.GetInt32(), acks.GetInt32(), outstanding.GetInt32(),
                        ready.GetInt32(), redelivered.GetInt32());
                    observed[i] = s;
                    var held = parked && c.Listener == Listener.Inline ? 1 : 0;
                    if (s.Delivered == expected[i] && s.Unacked == held && s.Acknowledged + held == expected[i] &&
                        s.Ready == 0) pending.Remove(name);
                }
                if (pending.Count > 0) await Task.Delay(200, deadline.Token);
            }
            return observed;
        }
        catch (OperationCanceledException e)
        {
            var missing = pending.Values.Select(c => $"{c.Slot} {observed[c.Slot - 1]}");
            throw new TimeoutException($"Missing broker evidence for {string.Join(", ", missing)}", e);
        }
    }

    // Confirm the control target contains this run's unique queue before stopping the fixture.
    public async Task<Reserve[]> Outage(Store store)
    {
        var names = await settings.Control("list_queues", "name");
        if (!names.Split(['\r', '\n']).Contains(cases[0].Queue(settings.Schema)))
            throw new InvalidOperationException("Wrong RabbitMQ control target");
        try
        {
            await settings.Control("stop_app");
            await store.Stage();
            var pending = await store.Pending();
            if (pending.Length != cases.Length) throw new InvalidOperationException("Incomplete outbox");
            try
            {
                await using var connection = await settings.Factory.CreateConnectionAsync();
                throw new InvalidOperationException("AMQP was reachable during the outage");
            }
            // Docker can accept TCP on a forwarded port and close it before the AMQP handshake.
            catch (BrokerUnreachableException e) when (e.GetBaseException() is EndOfStreamException or
                SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.ConnectionReset })
            {
                Console.WriteLine($"Broker offline. AMQP unavailable with {pending.Length} pending rows");
            }
            return pending;
        }
        finally
        {
            await settings.Control("start_app");
        }
    }
}
