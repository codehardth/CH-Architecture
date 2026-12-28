using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record Reservation(string Consumer, string Tenant, string Operation, int Units);
public abstract record Keyed(Reservation Request)
{
    // A tuple avoids collisions when a field contains a delimiter.
    [JsonIgnore]
    public string Key => JsonSerializer.Serialize(new[] { Request.Consumer, Request.Tenant, Request.Operation });
}
public sealed record KeyedReservation(Reservation Request) : Keyed(Request);
public sealed record TransactionalReservation(Reservation Request) : Keyed(Request);

public enum Guard { Inbox, WolverineKey, CheckThenInsert, Receipt, SqlTransaction }
public enum Fault { None, BeforeCommit, AfterCommit }
public enum Violation { None, DuplicateEffect, MissingConflict }
public record Delivery(Guid Id, Reservation Request);

// Expectations describe the intended business effects, including for broken controls.
public sealed record Scenario(string Name, Guard Guard, Delivery[] Deliveries, Reservation[] Expected,
    int Calls, bool Race = false, bool InFlight = false, Fault Fault = Fault.None, int Conflicts = 0, Violation Control = Violation.None)
{
    public static IEnumerable<Scenario> All()
    {
        static Delivery Send(Reservation request) => new(Guid.NewGuid(), request);
        static Reservation Reserve(string operation) => new("stock", "north", operation, 3);

        var same = Send(Reserve("redelivery"));
        yield return new("same envelope", Guard.Inbox, [same, same], [same.Request], 1);

        var repeat = Reserve("republished");
        yield return new("new envelopes, inbox only", Guard.Inbox, [Send(repeat), Send(repeat)], [repeat], 2,
            Control: Violation.DuplicateEffect);

        // Wolverine's logical key stops a repeat before the handler. The receipt stops it inside.
        static IEnumerable<Scenario> Repeats(Guard guard)
        {
            var wolverine = guard != Guard.Receipt;
            var first = Reserve($"repeat-{guard}");
            yield return new("new envelopes, same intent", guard, [Send(first), Send(first)], [first],
                wolverine ? 1 : 2);

            var a = Reserve($"scope-{guard}");
            var b = a with { Tenant = "south" };
            var c = a with { Consumer = "audit" };
            var d = a with { Operation = a.Operation + "-next" };
            yield return new("distinct tenant, consumer and operation", guard,
                [Send(a), Send(b), Send(c), Send(d)], [a, b, c, d], 4);

            var existing = Reserve($"conflict-{guard}");
            yield return new("same key, changed units", guard, [Send(existing), Send(existing with { Units = 7 })],
                [existing], wolverine ? 1 : 2, Conflicts: 1,
                Control: wolverine ? Violation.MissingConflict : Violation.None);
        }
        foreach (var guard in new[] { Guard.WolverineKey, Guard.Receipt })
            foreach (var test in Repeats(guard)) yield return test;

        var inflight = Reserve("in-flight");
        yield return new("second ID while first transaction is open", Guard.WolverineKey,
            [Send(inflight), Send(inflight)], [inflight], 1, InFlight: true);

        foreach (var guard in new[] { Guard.CheckThenInsert, Guard.Receipt })
        {
            var concurrent = Reserve($"race-{guard}");
            yield return new("two concurrent handlers", guard, [Send(concurrent), Send(concurrent)], [concurrent],
                2, Race: true, Control: guard == Guard.CheckThenInsert ? Violation.DuplicateEffect : Violation.None);
        }

        var rollback = Reserve("rollback");
        yield return new("retry before commit", Guard.Receipt, [Send(rollback)], [rollback], 2,
            Fault: Fault.BeforeCommit);
        foreach (var guard in new[] { Guard.Inbox, Guard.WolverineKey, Guard.Receipt })
        {
            var retry = Reserve($"retry-{guard}");
            yield return new("retry after commit", guard, [Send(retry)], [retry], 2, Fault: Fault.AfterCommit,
                Control: guard == Guard.Receipt ? Violation.None : Violation.DuplicateEffect);
        }

        foreach (var test in Repeats(Guard.SqlTransaction)) yield return test;
        var held = Reserve("in-flight-sql");
        yield return new("second ID while first transaction is open", Guard.SqlTransaction,
            [Send(held), Send(held)], [held], 1, InFlight: true);
        // The handler returns before Wolverine commits, so it has no point at which to fail after the commit.
        var undone = Reserve("rollback-sql");
        yield return new("retry before commit", Guard.SqlTransaction, [Send(undone)], [undone], 2,
            Fault: Fault.BeforeCommit);
    }
}

public sealed class Probe(Scenario scenario, int number)
{
    public Scenario Case { get; } = scenario;
    public int Number { get; } = number;
    public int Received;
    public int Calls;
    public int Conflicts;
    public int Faults;
    public ConcurrentDictionary<Guid, byte> Arrivals { get; } = new();
    public TaskCompletionSource InTransaction { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource AllowCommit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task Rendezvous(Guid id)
    {
        if (!Case.Race) return;
        if (!Arrivals.TryAdd(id, 0)) throw new InvalidOperationException("Repeated participant");
        if (Arrivals.Count == 2) _both.TrySetResult();
        await _both.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
