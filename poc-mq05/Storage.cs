using Npgsql;
using RabbitMQ.Client;

public sealed record Storage(Dictionary<Guid, string> Inbox, Dictionary<Guid, int> Effects,
    Dictionary<Guid, string> Letters)
{
    public static async Task<Storage> Read(NpgsqlDataSource db)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, status FROM wolverine_incoming_envelopes;
            SELECT id, units FROM effects;
            SELECT id, exception_type, message_type, octet_length(body) FROM wolverine_dead_letters;
            """);
        await using var reader = await cmd.ExecuteReaderAsync();
        var state = new Storage([], [], []);
        while (await reader.ReadAsync()) state.Inbox.Add(reader.GetGuid(0), reader.GetString(1));
        await reader.NextResultAsync();
        while (await reader.ReadAsync()) state.Effects.Add(reader.GetGuid(0), reader.GetInt32(1));
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            if (reader.GetString(2) != nameof(Reserve) || reader.GetInt32(3) <= 0)
                throw new InvalidOperationException("Invalid message in Wolverine dead letter storage");
            state.Letters.Add(reader.GetGuid(0), reader.GetString(1));
        }
        return state;
    }

    // A consumer ACK alone cannot establish that a durable handler has finished.
    public static async Task AwaitTerminal(NpgsqlDataSource db, IChannel channel, string dlq, Probe[] batch)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (true)
        {
            var state = await Read(db);
            var native = await channel.MessageCountAsync(dlq, limit.Token);
            var discarded = batch.Count(p => p.Case.Fault == Failure.Drop && Volatile.Read(ref p.Calls) > 0);
            if (state.Effects.Count + state.Letters.Count + native + discarded >= batch.Length &&
                !state.Inbox.ContainsValue("Incoming")) return;
            if (limit.Token.IsCancellationRequested)
                throw new TimeoutException("Missing terminal evidence");
            await Task.Delay(100, limit.Token);
        }
    }
}
