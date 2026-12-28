using Npgsql;

// A separate schema per run. The journal has no uniqueness constraint on (id, version):
// it must expose every duplicate committed by the broken controls.
public sealed class Store(NpgsqlDataSource db)
{
    public async Task Setup()
    {
        await using var cmd = db.CreateCommand("""
            CREATE TABLE orders (id text PRIMARY KEY, version int NOT NULL DEFAULT 0);
            CREATE TABLE received (
                id text NOT NULL, version int NOT NULL, kind text NOT NULL, units int NOT NULL,
                PRIMARY KEY (id, version));
            CREATE TABLE effects (
                seq bigint GENERATED ALWAYS AS IDENTITY, id text NOT NULL, version int NOT NULL, units int NOT NULL);
            CREATE TABLE conflicts (id text NOT NULL, version int NOT NULL);
            """);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task Create(string id)
    {
        await using var cmd = db.CreateCommand("INSERT INTO orders (id) VALUES ($1)");
        cmd.Parameters.AddWithValue(id);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<int> Current(string id)
    {
        await using var cmd = db.CreateCommand("SELECT version FROM orders WHERE id=$1");
        cmd.Parameters.AddWithValue(id);
        return (int)(await cmd.ExecuteScalarAsync() ?? throw new InvalidOperationException("Missing order"));
    }

    // A slot is immutable. Equal version and different business data is a conflict.
    private async Task<bool> Stage(OrderEvent e)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO received VALUES ($1,$2,$3,$4) ON CONFLICT DO NOTHING
            """);
        cmd.Parameters.AddWithValue(e.OrderId);
        cmd.Parameters.AddWithValue(e.Version);
        cmd.Parameters.AddWithValue(e.Event);
        cmd.Parameters.AddWithValue(e.Units);
        if (await cmd.ExecuteNonQueryAsync() == 1) return true;

        await using var check = db.CreateCommand("""
            INSERT INTO conflicts SELECT id,version FROM received
            WHERE id=$1 AND version=$2 AND (kind<>$3 OR units<>$4)
            """);
        check.Parameters.AddWithValue(e.OrderId);
        check.Parameters.AddWithValue(e.Version);
        check.Parameters.AddWithValue(e.Event);
        check.Parameters.AddWithValue(e.Units);
        return await check.ExecuteNonQueryAsync() == 0;
    }

    private async Task<OrderEvent?> NextSlot(string id, int version)
    {
        await using var cmd = db.CreateCommand("SELECT kind,units FROM received WHERE id=$1 AND version=$2");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(version);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? new(id, version, reader.GetString(0), reader.GetInt32(1)) : null;
    }

    // All strategies take the order row lock before allocating a journal position.
    // Only the guarded strategies require the previous version to still match.
    private async Task<bool> Write(OrderEvent e, bool compare)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using var update = new NpgsqlCommand(
            "UPDATE orders SET version=$2 WHERE id=$1" + (compare ? " AND version=$2-1" : ""), connection, tx);
        update.Parameters.AddWithValue(e.OrderId);
        update.Parameters.AddWithValue(e.Version);
        if (await update.ExecuteNonQueryAsync() == 0)
        {
            await tx.RollbackAsync();
            return false;
        }

        await using var effect = new NpgsqlCommand(
            "INSERT INTO effects (id,version,units) VALUES ($1,$2,$3)", connection, tx);
        effect.Parameters.AddWithValue(e.OrderId);
        effect.Parameters.AddWithValue(e.Version);
        effect.Parameters.AddWithValue(e.Units);
        await effect.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return true;
    }

    public async Task<int> Handle(OrderEvent e, Strategy strategy, Func<Task>? afterRead = null,
        Action? afterWrite = null)
    {
        if (strategy == Strategy.Blind)
        {
            await Write(e, false);
            return 0;
        }
        if (strategy is Strategy.ReadThenWrite or Strategy.SkipGap)
        {
            if (Policy.Next(await Current(e.OrderId), e.Version) != ActionKind.Apply) return 0;
            if (afterRead != null) await afterRead();
            return await Write(e, strategy == Strategy.SkipGap) ? 0 : 1;
        }

        // Commit the receipt before draining. A redelivery must try draining again
        // even if this same version has already been staged or applied: a later slot
        // may be waiting with its own delivery already acknowledged.
        if (!await Stage(e)) return 0;
        var lost = 0;
        while (true)
        {
            var current = await Current(e.OrderId);
            var next = await NextSlot(e.OrderId, current + 1);
            if (next == null) return lost;
            if (afterRead != null)
            {
                await afterRead();
                afterRead = null;
            }
            if (await Write(next, true)) afterWrite?.Invoke();
            else lost++;
        }
    }

    public async Task<History> Read(string id)
    {
        await using var cmd = db.CreateCommand("""
            SELECT version,
              ARRAY(SELECT version FROM effects WHERE id=$1 ORDER BY seq),
              ARRAY(SELECT version FROM received WHERE id=$1 AND version>o.version ORDER BY version),
              (SELECT count(*)::int FROM conflicts WHERE id=$1),
              (SELECT units FROM effects WHERE id=$1 AND version=2 ORDER BY seq LIMIT 1)
            FROM orders o WHERE id=$1
            """);
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) throw new InvalidOperationException("Missing order");
        return new(r.GetInt32(0), r.GetFieldValue<int[]>(1), r.GetFieldValue<int[]>(2), r.GetInt32(3),
            r.IsDBNull(4) ? null : r.GetInt32(4));
    }
}
