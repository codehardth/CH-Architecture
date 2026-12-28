using Discovery;
using System.Text.Json;

if (args is ["--inspect", var path])
{
    try
    {
        var graph = Wire.Read<Graph>(File.ReadAllText(path));
        var report = Wire.Inspect(graph);
        Console.Write(Wire.Write(report));
        return report.Quality switch { Quality.Complete => 0, Quality.Review => 3, _ => 2 };
    }
    catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException or ArgumentException)
    {
        // Never echo a rejected document, credential field, path or serializer exception.
        Console.WriteLine("""{"quality":"CheckFailed","code":"InvalidDocument"}""");
        return 2;
    }
}

if (args is not (["--check"] or ["--write"]))
{
    Console.Error.WriteLine("Use --check, --write or --inspect <graph.json>");
    return 2;
}
await Experiment.Run(args[0] == "--write");
return 0;
