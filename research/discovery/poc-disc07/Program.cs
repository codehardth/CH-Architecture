using Matching;
using System.Text.Json;

if (args is ["--match"])
{
    try
    {
        var report = Match.Join(Wire.Read<Batch>(Console.In.ReadToEnd()));
        Console.Write(Wire.Write(new { report.Level, rows = report.Rows.Length, unused = report.Unused.Length,
            ambiguous = report.Rows.Count(r => r.Partners.Length > 1), report.Issues }));
        return report.Level switch { Level.Pass => 0, Level.Block => 1, Level.Review => 3, _ => 2 };
    }
    catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException or ArgumentException)
    {
        Console.WriteLine("""{"level":"CheckFailed","issues":["InvalidInput"]}""");
        return 2;
    }
}
if (args is not (["--check"] or ["--write"])) return 2;
Study07.Run(args[0] == "--write");
return 0;
