using Adapters;
using Shop;
using System.Text.Json;

if (args is ["--inspect"] or ["--compare", _])
{
    try
    {
        var sample = Wire.Read<Observation>(Console.In.ReadToEnd());
        var result = args.Length == 1 ? Analysis.Inspect(sample)
            : Analysis.Compare(Wire.Read<Observation>(File.ReadAllText(args[1])), sample);
        Console.Write(Wire.Write(new
        {
            result.Verdict, result.Changes, result.Gaps,
            routes = sample.Routes.Length, receipts = sample.Receipts.Length
        }));
        return result.Verdict switch { Verdict.Pass => 0, Verdict.Block => 1, Verdict.Review => 3, _ => 2 };
    }
    catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException
        or IOException or UnauthorizedAccessException or ArgumentException or FormatException)
    {
        Console.WriteLine("""{"verdict":"CheckFailed","changes":[],"gaps":["InvalidInput"]}""");
        return 2;
    }
}

if (args is ["--check"] or ["--replay"] or ["--write"])
{
    Study.Run(args[0] == "--replay" ? Study.Replay() : await Lab.Run(), args[0] == "--write");
    return 0;
}
Console.Error.WriteLine("Use --inspect, --compare BASELINE, --replay, --check or --write");
return 2;
