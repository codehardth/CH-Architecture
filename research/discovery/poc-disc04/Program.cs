using System.Text.Json;
using Topology;

if (args is ["--inspect"] or ["--compare", _])
{
    try
    {
        var data = DefinitionReader.Read(Console.In.ReadToEnd());
        var result = args.Length == 1 ? Reconcile.Inspect(data)
            : Reconcile.Compare(DefinitionReader.Read(File.ReadAllText(args[1])), data);
        Console.Write(Wire.Write(new { result.Verdict, result.Changes, result.Issues, exchanges = data.Exchanges.Length,
            queues = data.Queues.Length, bindings = data.Bindings.Length, policies = data.Policies.Length }));
        return result.Verdict switch { Verdict.Pass => 0, Verdict.Block => 1, Verdict.Review => 3, _ => 2 };
    }
    catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or
        KeyNotFoundException or IOException or ArgumentException or FormatException or UnauthorizedAccessException)
    {
        Console.WriteLine("""{"verdict":"CheckFailed","issues":["InvalidInput"]}""");
        return 2;
    }
}
if (args is ["--check"] or ["--replay"] or ["--write"])
{
    Study.Run(args[0] == "--replay" ? Study.Replay() : await BrokerLab.Run(), args[0] == "--write");
    return 0;
}
Console.Error.WriteLine("Use --inspect, --compare DECLARATION, --replay, --check or --write");
return 2;
