using Npgsql;
using Wolverine;

public sealed class Transient : Exception;
public sealed class Permanent : Exception;
public sealed class Misclassified : Exception;
public sealed class ShortBudget : Exception;
public sealed class ExcessBudget : Exception;
public sealed class Dropped : Exception;

public sealed class ReservationHandler
{
    public static Task Handle(Reserve request, Envelope envelope, Worker worker) =>
        worker.Run(envelope.Id, request);
}

public sealed class Worker(NpgsqlDataSource db, Dictionary<Guid, Probe> probes)
{
    public async Task Run(Guid id, Reserve request)
    {
        var probe = probes[id];
        if (request.Units != probe.Index) throw new InvalidOperationException("Wrong payload");
        var call = Interlocked.Increment(ref probe.Calls);
        if (call == 1)
        {
            probe.Entered.TrySetResult();
            await probe.Release.Task.WaitAsync(TimeSpan.FromSeconds(100));
        }

        var test = probe.Case;
        Exception? fault = test.Fault switch
        {
            Failure.Permanent => new Permanent(),
            Failure.RetryPermanent => new Misclassified(),
            Failure.Drop => new Dropped(),
            Failure.Transient when call <= test.Failures => new Transient(),
            Failure.TooFew when call <= test.Failures => new ShortBudget(),
            Failure.TooMany when call <= test.Failures => new ExcessBudget(),
            _ => null
        };
        if (fault != null)
        {
            Interlocked.Increment(ref probe.Failures);
            throw fault;
        }

        await using var cmd = db.CreateCommand("INSERT INTO effects VALUES (@id, @units)");
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("units", request.Units);
        await cmd.ExecuteNonQueryAsync();
    }
}
