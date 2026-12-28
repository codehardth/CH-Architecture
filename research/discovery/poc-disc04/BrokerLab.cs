using RabbitMQ.Client;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Topology;

public sealed record Witness(string[] Normal, string[] Rejected, string Dlx, string DeadKey);
public sealed record CaptureResult(string Name, Inventory Observed, Witness Witness);

public static class BrokerLab
{
    public static async Task<CaptureResult[]> Run()
    {
        var amqp = new Uri(Environment.GetEnvironmentVariable("DISC04_AMQP") ?? "");
        if (amqp.Host != "127.0.0.1" || amqp.Scheme != "amqp" || !amqp.UserInfo.Contains(':'))
            throw new ArgumentException("Use a disposable loopback broker");
        var factory = new ConnectionFactory { Uri = amqp, AutomaticRecoveryEnabled = false };
        var port = int.Parse(Environment.GetEnvironmentVariable("DISC04_MANAGEMENT_PORT") ?? "");
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/api/"), Timeout = TimeSpan.FromSeconds(20)
        };
        var login = Encoding.UTF8.GetBytes($"{factory.UserName}:{factory.Password}");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(login));
        var samples = new List<CaptureResult>();
        foreach (var trial in Cases.All)
        {
            Console.WriteLine($"Probing {trial.Name}");
            var scope = $"disc04_{Guid.NewGuid():N}";
            using var create = await http.PutAsJsonAsync("vhosts/" + scope, new { });
            create.EnsureSuccessStatusCode();
            try
            {
                using var grant = await http.PutAsJsonAsync($"permissions/{scope}/{Uri.EscapeDataString(factory.UserName)}",
                    new { configure = ".*", write = ".*", read = ".*" });
                grant.EnsureSuccessStatusCode();
                var seed = Cases.Install(trial);
                seed["original_vhost_name"] = scope;
                using var deploy = await http.PostAsJsonAsync("definitions/" + scope, seed);
                deploy.EnsureSuccessStatusCode();
                var observed = await Discover(http, scope);
                factory.VirtualHost = scope;
                await using var connection = await factory.CreateConnectionAsync();
                await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
                var witness = await Probe(channel, observed, trial.Normal.Split(',').Length, trial.Rejected.Split(',').Length);
                if (Wire.Write(observed) != Wire.Write(await Discover(http, scope)))
                    throw new InvalidDataException("Topology changed during capture");
                samples.Add(new(trial.Name, observed, witness));
            }
            finally
            {
                using var deleted = await http.DeleteAsync("vhosts/" + scope);
                deleted.EnsureSuccessStatusCode();
            }
        }
        await VerifyGaps(http);
        return samples.ToArray();
    }

    // Read these gaps from a real export, so a fixture cannot invent the format.
    private static async Task VerifyGaps(HttpClient http)
    {
        var scope = $"disc04_{Guid.NewGuid():N}";
        using var create = await http.PutAsJsonAsync("vhosts/" + scope, new { });
        create.EnsureSuccessStatusCode();
        try
        {
            var seed = Cases.Install(Cases.All[0]);
            seed["original_vhost_name"] = scope;
            using var deploy = await http.PostAsJsonAsync("definitions/" + scope, seed);
            deploy.EnsureSuccessStatusCode();
            using var policy = await http.PutAsJsonAsync($"operator-policies/{scope}/expire", new Dictionary<string, object>
            {
                ["pattern"] = "^stock$", ["apply-to"] = "queues", ["priority"] = 0,
                ["definition"] = new Dictionary<string, int> { ["message-ttl"] = 60000 }
            });
            policy.EnsureSuccessStatusCode();
            foreach (var value in new[] { "all", "any" })
            {
                using var bind = await http.PostAsJsonAsync($"bindings/{scope}/e/orders/q/stock",
                    new { routing_key = "order.*", arguments = new Dictionary<string, string> { ["x-match"] = value } });
                bind.EnsureSuccessStatusCode();
            }
            var result = Reconcile.Inspect(DefinitionReader.Read(await http.GetStringAsync("definitions/" + scope)));
            if (result.Verdict != Verdict.Review || !result.Issues.SequenceEqual(["BindingArguments", "OperatorPolicy"]))
                throw new InvalidOperationException("The export hid an unsupported feature. " + Wire.Write(result));
            Console.WriteLine("Operator policy and binding arguments in a broker export require review");
        }
        finally
        {
            using var deleted = await http.DeleteAsync("vhosts/" + scope);
            deleted.EnsureSuccessStatusCode();
        }
    }

    private static async Task<Inventory> Discover(HttpClient http, string scope)
    {
        var actual = DefinitionReader.Read(await http.GetStringAsync("definitions/" + scope));
        if (actual.Vhost != scope) throw new InvalidDataException("Wrong observation scope");
        actual = DefinitionReader.WithExchangeDetails(actual,
            await http.GetStringAsync($"exchanges/{scope}?disable_stats=true"));
        // The temporary vhost represents shop in this experiment only.
        return actual with { Vhost = "shop" };
    }

    private static async Task<Witness> Probe(IChannel channel, Inventory actual, int deliveries, int rejections)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token = deadline.Token;
        var id = Guid.NewGuid();
        var props = new BasicProperties { MessageId = id.ToString(), Persistent = true, ContentType = "application/octet-stream" };
        await channel.BasicPublishAsync("orders", Cases.Key, true, props, id.ToByteArray(), token);

        // Counts bound the wait. Scan every queue without using the predicted destination names.
        async Task<List<(string Queue, BasicGetResult Item)>> Collect(int count)
        {
            var copies = new List<(string Queue, BasicGetResult Item)>();
            while (copies.Count < count)
            {
                foreach (var queue in actual.Queues)
                {
                    var item = await channel.BasicGetAsync(queue.Name, false, token);
                    if (item == null) continue;
                    if (item.BasicProperties.MessageId != id.ToString())
                        throw new InvalidDataException("Message ID changed");
                    if (!item.Body.Span.SequenceEqual(id.ToByteArray()))
                        throw new InvalidDataException("Message body changed");
                    copies.Add((queue.Name, item));
                }
                if (copies.Count < count) await Task.Delay(15, token);
            }
            if (copies.Count != count || copies.Select(x => x.Queue).Distinct().Count() != count)
                throw new InvalidDataException("Extra or duplicate delivery");
            return copies;
        }

        var normal = await Collect(deliveries);
        var stock = normal.Single(x => x.Queue == "stock").Item;
        foreach (var (queue, item) in normal)
        {
            if (item.Redelivered || item.Exchange != "orders" || item.RoutingKey != Cases.Key ||
                item.BasicProperties.Headers?.ContainsKey("x-death") == true)
                throw new InvalidDataException("Unexpected initial delivery");
            if (queue != "stock") await channel.BasicAckAsync(item.DeliveryTag, false, token);
        }

        await channel.BasicRejectAsync(stock.DeliveryTag, false, token);
        var rejected = await Collect(rejections);
        // A first receipt at the DLQ can carry the prior delivery's flag. Track it
        // separately from queue multiplicity and the broker's rejection history.
        Console.WriteLine($"Dead letters marked redelivered: {rejected.Count(x => x.Item.Redelivered)}/{rejected.Count}");
        var first = rejected.First().Item;
        foreach (var (_, item) in rejected)
        {
            if (item.BasicProperties.Headers?["x-death"] is not IList<object?> { Count: 1 } deaths ||
                deaths[0] is not IDictionary<string, object?> death ||
                Text(death, "queue") != "stock" || Text(death, "reason") != "rejected" ||
                Text(death, "exchange") != "orders" || Convert.ToInt64(death["count"]) != 1 ||
                death["routing-keys"] is not IList<object?> { Count: 1 } keys ||
                keys[0] is not byte[] originalKey || Encoding.UTF8.GetString(originalKey) != Cases.Key ||
                item.Exchange != first.Exchange || item.RoutingKey != first.RoutingKey)
                throw new InvalidDataException("Unexpected rejection route");
            await channel.BasicAckAsync(item.DeliveryTag, false, token);
        }
        foreach (var q in actual.Queues)
        {
            var state = await channel.QueueDeclarePassiveAsync(q.Name, token);
            if (state.ConsumerCount != 0 || state.MessageCount != 0)
                throw new InvalidDataException($"Unexpected receiver or extra delivery on {q.Name}");
        }
        return new(normal.Select(x => x.Queue).Order(StringComparer.Ordinal).ToArray(),
            rejected.Select(x => x.Queue).Order(StringComparer.Ordinal).ToArray(), first.Exchange, first.RoutingKey);
    }

    private static string Text(IDictionary<string, object?> fields, string name) =>
        Encoding.UTF8.GetString((byte[])fields[name]!);
}
