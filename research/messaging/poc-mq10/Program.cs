using Npgsql;
if (args is ["--worker", var schema])
{
    var settings = Settings.Load(schema);
    await using var db = NpgsqlDataSource.Create(settings.Scoped);
    using var worker = Worker.Build(settings, db, Scenario.All(), true);
    await worker.StartAsync();
    Console.WriteLine("Wolverine ready");
    await Task.Delay(Timeout.InfiniteTimeSpan);
    return;
}

if (args is not (["--check"] or ["--write"] or ["--replay"]))
    throw new ArgumentException("Use --replay for stored evidence or --check / --write for the isolated live fixture");
var cases = Scenario.All();
var samples = args[0] == "--replay" ? Evidence.Replay()
    : await new Lab(Settings.Load($"mq10_{Guid.NewGuid():N}"), cases).Run();
Evidence.Verify(cases, samples, args[0] == "--write");
