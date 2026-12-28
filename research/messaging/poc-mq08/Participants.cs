using Npgsql;

// Each row represents a committed local transaction. No ambient transaction is
// shared with Wolverine or with the other participant.
public sealed record Receipt(Op Op, Notice Notice, int Units, int Cents, bool Reused, int Attempt);
public sealed record Fixtures(IReadOnlyDictionary<Guid, Scenario> Cases);

public sealed class Participants(NpgsqlDataSource db, Fixtures fixtures)
{
    public async Task Create()
    {
        await using var setup = db.CreateCommand("""
            CREATE TABLE claims (
                checkout uuid, op text, PRIMARY KEY (checkout,op));
            CREATE TABLE journal (
                seq bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                checkout uuid NOT NULL, op text NOT NULL, notice text NOT NULL,
                units int NOT NULL, cents int NOT NULL, reused boolean NOT NULL, attempt int NOT NULL);
            """);
        await setup.ExecuteNonQueryAsync();
    }

    public async Task Execute(Guid id, Op op, int attempt)
    {
        var spec = fixtures.Cases[id];
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        NpgsqlCommand Command(string sql)
        {
            var cmd = new NpgsqlCommand(sql, connection, tx);
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(op.ToString());
            return cmd;
        }

        var notice = op switch
        {
            Op.Reserve => spec.Fault == Fault.OutOfStock ? Notice.Unavailable : Notice.Reserved,
            Op.Charge => spec.Fault == Fault.Decline ? Notice.Declined : Notice.Charged,
            Op.Release => attempt == 1 && spec.Fault is Fault.ReleaseOnce or Fault.BothOnce ? Notice.ReleaseFailed : Notice.Released,
            Op.Refund => attempt == 1 && spec.Fault is Fault.RefundOnce or Fault.BothOnce ? Notice.RefundFailed : Notice.Refunded,
            _ => throw new InvalidOperationException("Unknown participant command")
        };

        // A failed compensation has no effect and consumes no successful claim.
        // Controls bypass the claim to make repeated effects visible in the journal.
        var reused = false;
        if (notice is not (Notice.ReleaseFailed or Notice.RefundFailed) && spec.Rule != Rule.RepeatEffects)
        {
            await using var claim = Command("INSERT INTO claims VALUES ($1,$2) ON CONFLICT DO NOTHING");
            reused = await claim.ExecuteNonQueryAsync() == 0;
        }
        var units = reused ? 0 : notice switch { Notice.Reserved => 2, Notice.Released => -2, _ => 0 };
        var cents = reused ? 0 : notice switch { Notice.Charged => 1200, Notice.Refunded => -1200, _ => 0 };
        await using var append = Command("""
            INSERT INTO journal (checkout,op,notice,units,cents,reused,attempt) VALUES ($1,$2,$3,$4,$5,$6,$7)
            """);
        append.Parameters.AddWithValue(notice.ToString());
        append.Parameters.AddWithValue(units);
        append.Parameters.AddWithValue(cents);
        append.Parameters.AddWithValue(reused);
        append.Parameters.AddWithValue(attempt);
        await append.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    public async Task<Receipt[]> Read(Guid id)
    {
        await using var query = db.CreateCommand("""
            SELECT op,notice,units,cents,reused,attempt FROM journal WHERE checkout=$1 ORDER BY seq
            """);
        query.Parameters.AddWithValue(id);
        await using var reader = await query.ExecuteReaderAsync();
        var result = new List<Receipt>();
        while (await reader.ReadAsync())
            result.Add(new(Enum.Parse<Op>(reader.GetString(0)), Enum.Parse<Notice>(reader.GetString(1)),
                reader.GetInt32(2), reader.GetInt32(3), reader.GetBoolean(4), reader.GetInt32(5)));
        return result.ToArray();
    }
}
