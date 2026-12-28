using Npgsql;
using Wolverine;
using Wolverine.Attributes;

public sealed class ReservationHandler
{
    public static Task Handle(Reservation request, Envelope envelope, Consumer consumer) =>
        consumer.Reserve(envelope.Id, request, keyed: false);

    [Deduplicated(ValueSource.InputMember, nameof(KeyedReservation.Key))]
    public static Task Handle(KeyedReservation message, Envelope envelope, Consumer consumer) =>
        consumer.Reserve(envelope.Id, message.Request, keyed: true);
}

public sealed class InjectedFailure(Fault point) : Exception($"MQ04 injected {point}");

// The fixture chooses the guard and fault from a pre-registered envelope ID.
// Publishers cannot switch off the guard by changing the request body.
public sealed class Consumer(NpgsqlDataSource db, Probe[] probes)
{
    private readonly Dictionary<Guid, Probe> _byId = probes
        .SelectMany(p => p.Case.Deliveries.Distinct().Select(d => (d.Id, Probe: p)))
        .ToDictionary(x => x.Id, x => x.Probe);

    public async Task Reserve(Guid id, Reservation request, bool keyed)
    {
        var probe = _byId[id];
        var test = probe.Case;
        if (keyed != (test.Guard == Guard.WolverineKey) ||
            !test.Deliveries.Contains(new Delivery(id, request)))
            throw new InvalidOperationException($"Unexpected delivery for {test.Name}");

        var attempt = Interlocked.Increment(ref probe.Calls);
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        NpgsqlCommand Statement(string sql)
        {
            var cmd = new NpgsqlCommand(sql, connection, tx);
            cmd.Parameters.AddWithValue("consumer", request.Consumer);
            cmd.Parameters.AddWithValue("tenant", request.Tenant);
            cmd.Parameters.AddWithValue("operation", request.Operation);
            cmd.Parameters.AddWithValue("units", request.Units);
            cmd.Parameters.AddWithValue("probe", probe.Number);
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

        await using var effect = Statement("""
            INSERT INTO effects (consumer, tenant, operation, units, probe)
            VALUES (@consumer, @tenant, @operation, @units, @probe)
            """);
        await effect.ExecuteNonQueryAsync();
        if (test.InFlight && attempt == 1)
        {
            probe.InTransaction.TrySetResult();
            await probe.AllowCommit.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        Inject(Fault.BeforeCommit);
        await tx.CommitAsync();
        Inject(Fault.AfterCommit);

        void Inject(Fault point)
        {
            if (attempt != 1 || test.Fault != point) return;
            Interlocked.Increment(ref probe.Faults);
            throw new InjectedFailure(point);
        }
    }
}
