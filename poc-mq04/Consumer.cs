using Npgsql;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.RDBMS;

public sealed class ReservationHandler
{
    public static Task Handle(Reservation request, Envelope envelope, Consumer consumer) =>
        consumer.Reserve(envelope.Id, request);

    [Deduplicated(ValueSource.InputMember, nameof(KeyedReservation.Key))]
    public static Task Handle(KeyedReservation message, Envelope envelope, Consumer consumer) =>
        consumer.Reserve(envelope.Id, message.Request, Guard.WolverineKey);

    // Wolverine opens and commits this transaction, so the claim, the effect and the inbox mark share it.
    [SqlTransaction, Deduplicated(ValueSource.InputMember, nameof(TransactionalReservation.Key))]
    public static Task Handle(TransactionalReservation message, Envelope envelope, Consumer consumer, NpgsqlTransaction tx) =>
        consumer.ReserveIn(tx, envelope.Id, message.Request);
}

public sealed class InjectedFailure(Fault point) : Exception($"MQ04 injected {point}");

// The fixture chooses the guard and fault from a pre-registered envelope ID.
// Publishers cannot switch off the guard by changing the request body.
public sealed class Consumer(NpgsqlDataSource db, Probe[] probes)
{
    private readonly Dictionary<Guid, Probe> _byId = probes
        .SelectMany(p => p.Case.Deliveries.Distinct().Select(d => (d.Id, Probe: p)))
        .ToDictionary(x => x.Id, x => x.Probe);

    public async Task ReserveIn(NpgsqlTransaction tx, Guid id, Reservation request)
    {
        var (probe, attempt) = Begin(id, request, Guard.SqlTransaction);
        await using var effect = new NpgsqlCommand(InsertEffect, tx.Connection, tx);
        Bind(effect, request, probe);
        await effect.ExecuteNonQueryAsync();
        await HoldOpen(probe, attempt);
        Inject(probe, attempt, Fault.BeforeCommit);
    }

    // The handler owns its transaction here. Wolverine's logical claim is written separately.
    public async Task Reserve(Guid id, Reservation request, Guard? route = null)
    {
        var (probe, attempt) = Begin(id, request, route);
        var test = probe.Case;
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        NpgsqlCommand Statement(string sql)
        {
            var cmd = new NpgsqlCommand(sql, connection, tx);
            Bind(cmd, request, probe);
            return cmd;
        }

        if (test.Guard == Guard.CheckThenInsert)
        {
            // Intentionally unsafe. Both workers must observe the empty state before either writes.
            await using var check = Statement("""
                SELECT 1 FROM effects
                WHERE consumer=@consumer AND tenant=@tenant AND operation=@operation
                """);
            if (await check.ExecuteScalarAsync() is not null) return;
        }
        await probe.Rendezvous(id);

        if (test.Guard == Guard.Receipt)
        {
            await using var claim = Statement("""
                INSERT INTO receipts (consumer, tenant, operation, units, probe)
                VALUES (@consumer, @tenant, @operation, @units, @probe)
                ON CONFLICT (consumer, tenant, operation) DO NOTHING
                """);
            if (await claim.ExecuteNonQueryAsync() == 0)
            {
                // In READ COMMITTED this new statement sees the winning transaction.
                await using var lookup = Statement("""
                    SELECT units FROM receipts
                    WHERE consumer=@consumer AND tenant=@tenant AND operation=@operation
                    """);
                var prior = await lookup.ExecuteScalarAsync() ?? throw new InvalidOperationException("Missing receipt");
                if ((int)prior != request.Units) Interlocked.Increment(ref probe.Conflicts);
                await tx.CommitAsync();
                return;
            }
        }

        await using var effect = Statement(InsertEffect);
        await effect.ExecuteNonQueryAsync();
        await HoldOpen(probe, attempt);
        Inject(probe, attempt, Fault.BeforeCommit);
        await tx.CommitAsync();
        Inject(probe, attempt, Fault.AfterCommit);
    }

    private const string InsertEffect = """
        INSERT INTO effects (consumer, tenant, operation, units, probe)
        VALUES (@consumer, @tenant, @operation, @units, @probe)
        """;

    // A null route is the plain queue shared by the guards that need no Wolverine key.
    private (Probe Probe, int Attempt) Begin(Guid id, Reservation request, Guard? route)
    {
        var probe = _byId[id];
        var test = probe.Case;
        Guard? expected = test.Guard is Guard.WolverineKey or Guard.SqlTransaction ? test.Guard : null;
        if (route != expected || !test.Deliveries.Contains(new Delivery(id, request)))
            throw new InvalidOperationException($"Unexpected delivery for {test.Name}");
        return (probe, Interlocked.Increment(ref probe.Calls));
    }

    private static void Bind(NpgsqlCommand cmd, Reservation request, Probe probe)
    {
        cmd.Parameters.AddWithValue("consumer", request.Consumer);
        cmd.Parameters.AddWithValue("tenant", request.Tenant);
        cmd.Parameters.AddWithValue("operation", request.Operation);
        cmd.Parameters.AddWithValue("units", request.Units);
        cmd.Parameters.AddWithValue("probe", probe.Number);
    }

    private static async Task HoldOpen(Probe probe, int attempt)
    {
        if (!probe.Case.InFlight || attempt != 1) return;
        probe.InTransaction.TrySetResult();
        await probe.AllowCommit.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static void Inject(Probe probe, int attempt, Fault point)
    {
        if (attempt != 1 || probe.Case.Fault != point) return;
        Interlocked.Increment(ref probe.Faults);
        throw new InjectedFailure(point);
    }
}
