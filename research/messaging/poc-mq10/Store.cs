using Npgsql;
using Recovery;

public sealed class Store(NpgsqlDataSource db, Scenario[] cases)
{
    public async Task Create()
    {
        await using var setup = db.CreateCommand("""
            create table claims (slot int, token text, order_id int, primary key (slot, token));
            create table effects (slot int, order_id int, units int, id uuid);
            create table journal (slot int, id uuid, stage text);
            create table outbox (slot int primary key, id uuid unique, order_id int, units int, sent bool default false);
            """);
        await setup.ExecuteNonQueryAsync();
    }

    public async Task<int> Count(string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public async Task Stage()
    {
        foreach (var c in cases)
        {
            var request = c.Body(Delivery.FollowUp);
            await using var cmd = db.CreateCommand("insert into outbox(slot,id,order_id,units) values ($1,$2,$3,$4)");
            cmd.Parameters.AddWithValue(c.Slot);
            cmd.Parameters.AddWithValue(c.Id(Delivery.FollowUp));
            cmd.Parameters.AddWithValue(request.Order);
            cmd.Parameters.AddWithValue(request.Units);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task<Reserve[]> Pending()
    {
        await using var cmd = db.CreateCommand("select slot,id,order_id,units from outbox where not sent order by slot");
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new List<Reserve>();
        while (await reader.ReadAsync())
        {
            var body = new Reserve(reader.GetInt32(0), reader.GetInt32(2), reader.GetInt32(3));
            var c = cases.Single(c => c.Slot == body.Slot);
            if (c.Id(Delivery.FollowUp) != reader.GetGuid(1) || c.Body(Delivery.FollowUp) != body)
                throw new InvalidDataException("Outbox identity changed");
            result.Add(body);
        }
        return result.ToArray();
    }

    public async Task Confirm(Guid id)
    {
        await using var cmd = db.CreateCommand("update outbox set sent = true where id = $1 and not sent");
        cmd.Parameters.AddWithValue(id);
        if (await cmd.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException("Unexpected sent marker");
    }

    // Read only committed rows, through a connection independent of the worker.
    public async Task<CommitState[]> Read()
    {
        await using var cmd = db.CreateCommand("""
            select slot, order_id, units, id from effects;
            select slot, order_id from claims;
            select slot, id from journal where stage='finished';
            select id, status from wolverine_incoming_envelopes;
            select count(*) from wolverine_dead_letters;
            """);
        await using var rows = await cmd.ExecuteReaderAsync();
        var effects = new List<(int Slot, int Order, int Units)>();
        var claims = new List<int>();
        var completions = new List<Guid>();
        var statuses = new Dictionary<Guid, string>();
        while (await rows.ReadAsync())
        {
            var c = cases.Single(c => c.Slot == rows.GetInt32(0));
            var delivery = Enum.GetValues<Delivery>().Single(d => c.Id(d) == rows.GetGuid(3));
            var order = rows.GetInt32(1);
            var units = rows.GetInt32(2);
            if (c.Body(delivery).Order != order || c.Body(delivery).Units != units)
                throw new InvalidDataException("Unexpected business effect");
            effects.Add((c.Slot, order, units));
        }
        await rows.NextResultAsync();
        while (await rows.ReadAsync())
        {
            var slot = rows.GetInt32(0);
            var order = rows.GetInt32(1);
            if (order == slot * 10) claims.Add(slot);
            else if (order != slot * 10 + 1) throw new InvalidDataException("Unknown claim");
        }
        await rows.NextResultAsync();
        while (await rows.ReadAsync())
        {
            var c = cases.Single(c => c.Slot == rows.GetInt32(0));
            var id = rows.GetGuid(1);
            if (!Enum.GetValues<Delivery>().Any(d => c.Id(d) == id)) throw new InvalidDataException("Unknown completion");
            completions.Add(id);
        }
        await rows.NextResultAsync();
        while (await rows.ReadAsync()) statuses.Add(rows.GetGuid(0), rows.GetString(1));
        await rows.NextResultAsync();
        await rows.ReadAsync();
        if (rows.GetInt64(0) != 0) throw new InvalidOperationException("Unexpected Wolverine dead letter");

        return cases.Select(c =>
        {
            var first = effects.Where(e => e.Order == c.Body(Delivery.Original).Order).ToArray();
            var follow = effects.Count(e => e.Order == c.Body(Delivery.FollowUp).Order);
            int Finished(Delivery d) => completions.Count(id => id == c.Id(d));
            return new CommitState(claims.Count(i => i == c.Slot), first.Length, first.Sum(e => e.Units),
                Finished(Delivery.Original), statuses.GetValueOrDefault(c.Id(Delivery.Original), "None"),
                follow, Finished(Delivery.FollowUp), Finished(Delivery.Reissued));
        }).ToArray();
    }
}
