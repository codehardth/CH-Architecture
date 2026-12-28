using Adapters;
using AuthorizationCoverage;
using Resolution;
using Study;
using System.Text.Json;

if (args is ["--check"] or ["--write"])
{
    Experiment.Run(args[0] == "--write");
    return 0;
}

try
{
    var argsLeft = args.AsSpan();
    Domain kind;
    string service = "";
    if (argsLeft is ["--http", var name, ..])
    {
        kind = Domain.Http;
        service = name;
        argsLeft = argsLeft[2..];
    }
    else if (argsLeft is ["--mq", ..])
    {
        kind = Domain.Messaging;
        argsLeft = argsLeft[1..];
    }
    else throw new ArgumentException();

    var rules = new Policy([], []);
    if (argsLeft is ["--policy", var path, ..])
    {
        rules = PolicyFile.Parse(File.ReadAllText(path), kind);
        argsLeft = argsLeft[2..];
    }
    var day = argsLeft.Length == 0 ? DateOnly.FromDateTime(DateTime.UtcNow) :
        argsLeft is ["--as-of", var date] ? PolicyFile.Date(date) : throw new ArgumentException();
    var json = Console.In.ReadToEnd();
    var source = kind == Domain.Http ? Study.Capture.Http(service, Wire.Read<Snapshot>(json))
        : Study.Capture.Messaging(Wire.Read<Observation>(json));
    var report = Resolver.Run(source, rules, day);
    // Pointers and rule IDs allow the holder of both inputs to recover the
    // reasoning without logging identities, permissions, owners or reasons.
    Console.Write(Wire.Write(new
    {
        asOf = day, report.Level,
        decisions = report.Decisions.Select(d => new { d.Pointer, d.Matching, d.Selected,
            d.BeforeException, d.Result, d.Applied }),
        report.Exceptions, report.Issues
    }));
    return report.Level switch { Level.Pass => 0, Level.Block => 1, Level.Review => 3, _ => 2 };
}
catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException
    or IOException or UnauthorizedAccessException or ArgumentException or FormatException)
{
    Console.WriteLine("""{"level":"CheckFailed","code":"InvalidInput"}""");
    return 2;
}
