using ArchitectureDrift;
using RabbitMQ.Client;
using System.Net.Http.Json;
using System.Security.Cryptography;

public sealed record Permissions(string Name, Probe[] Probes);

public sealed class AccessLab(Uri uri, HttpClient http, string vhost, string prefix, string exchange)
{
    // Independent installation plan. The checker never receives these expressions.
    public static readonly string[] Profiles = ["standard", "equivalent", "extraRead", "extraPublish", "lostRead", "lostPublish"];

    private async Task Put(string path, object body)
    {
        using var response = await http.PutAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
    }

    public async Task<Permissions> Measure(string profile)
    {
        var results = new List<Probe>();
        foreach (var service in new[] { "orders", "inventory", "analytics" })
        {
            var read = (service, profile) switch
            {
                ("inventory", "lostRead") => "^$",
                ("inventory", _) => $"^{prefix}stock$",
                ("analytics", "extraRead") => $"^{prefix}(stock|reports)$",
                ("analytics", "equivalent") => $"^{prefix}(reports)$",
                ("analytics", _) => $"^{prefix}reports$",
                _ => "^$"
            };
            var topic = (service, profile) switch
            {
                ("orders", "lostPublish") => "^$",
                ("orders", _) => @"^order\.created$",
                ("inventory", "extraPublish") => @"^(order\.created|stock\.reserved)$",
                ("inventory", _) => @"^stock\.reserved$",
                _ => "^$"
            };
            var user = prefix + profile + "_" + service;
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var scope = $"{Uri.EscapeDataString(vhost)}/{user}";
            await Put($"api/users/{user}", new { password, tags = "" });
            try
            {
                var write = service == "analytics" ? "^$" : $"^{exchange}$";
                await Put($"api/permissions/{scope}", new { configure = "^$", write, read });
                await Put($"api/topic-permissions/{scope}", new { exchange, write = topic, read = "^$" });
                var factory = new ConnectionFactory
                {
                    Uri = uri, UserName = user, Password = password, AutomaticRecoveryEnabled = false
                };
                await using var connection = await factory.CreateConnectionAsync();
                Right[] tests = [
                    new(Operation.Read, service, "stock"), new(Operation.Read, service, "reports"),
                    new(Operation.Publish, service, "order.created"), new(Operation.Publish, service, "stock.reserved")
                ];
                foreach (var test in tests) results.Add(new(test, await Allowed(connection, test)));
            }
            finally
            {
                using var deleted = await http.DeleteAsync($"api/users/{user}");
                deleted.EnsureSuccessStatusCode();
            }
        }
        return new(profile, results.ToArray());
    }

    // Probe empty queues and an unbound exchange before any Wolverine traffic. A broker
    // refusal closes the channel. Never reuse it or count a timeout as a denial.
    private async Task<bool> Allowed(IConnection connection, Right right)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), token);
        try
        {
            if (right.Operation == Operation.Read)
            {
                if (await channel.BasicGetAsync(prefix + right.Resource, false, token) != null)
                    throw new InvalidOperationException("Expected an empty probe queue");
            }
            else
            {
                await channel.BasicPublishAsync(exchange, right.Resource, false, new BasicProperties(),
                    ReadOnlyMemory<byte>.Empty, token);
            }
            return true;
        }
        catch (Exception) when (!token.IsCancellationRequested &&
            channel.CloseReason is { Initiator: ShutdownInitiator.Peer, ReplyCode: 403, ClassId: 60 } reason &&
            reason.MethodId == (right.Operation == Operation.Read ? 70 : 40))
        {
            return false;
        }
    }
}
