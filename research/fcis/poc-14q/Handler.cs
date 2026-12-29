namespace Billing;

public sealed record Request(string Route, Command Command, Invoice? Current,
                             DateTimeOffset First, DateTimeOffset Second);

public static class Handler
{
    public static object Handle(Request request)
    {
        int reads = 0;
        DateTimeOffset ReadClock() => ++reads == 1 ? request.First : request.Second;

        var instant = ReadClock();
        var booked = Calendar.BusinessDay(instant);
        var effective = request.Route switch
        {
            "reread" => Calendar.BusinessDay(ReadClock()),
            "host" => DateOnly.FromDateTime(instant.LocalDateTime),
            "utc" => DateOnly.FromDateTime(instant.UtcDateTime),
            _ => booked
        };
        var period = effective.Year * 100 + effective.Month;
        var cmd = request.Command;
        var result = request.Route switch
        {
            "api" => Api(request.Current, cmd, period),
            "reread" or "host" or "utc" => Lifecycle.Apply(request.Current, cmd, period),
            "import" => Import(request.Current, cmd, period),
            // Negative control. A legacy writer creates a row without going through Billing.
            "unsafe" when request.Current is null && cmd.Action == "create" =>
                new Decision("accepted", new(cmd.Id, period, cmd.Amount, "draft", 1)),
            _ => throw new ArgumentException("unknown entry")
        };

        return new
        {
            cmd.Key, Reads = reads, AuditDay = DateOnly.FromDateTime(instant.UtcDateTime),
            Booked = booked, Effective = effective, result.Reason, result.Save
        };
    }

    private static Decision Api(Invoice? current, Command command, int period)
    {
        ManualId id;
        try { id = ManualId.From(command.Id); }
        catch (ArgumentOutOfRangeException) { return new("identity", null); }
        return Lifecycle.Apply(current, command with { Id = id.Value }, period);
    }

    private static Decision Import(Invoice? current, Command record, int period)
    {
        GeneratedId id;
        try { id = GeneratedId.From(record.Id); }
        catch (Vogen.ValueObjectValidationException) { return new("identity", null); }
        return Lifecycle.Apply(current, record with { Id = id.Value }, period);
    }
}
