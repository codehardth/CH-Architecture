using Architecture.Core;
using System.Text.Json;

static Verdict ReadCase(JsonElement input)
{
    if (input.ValueKind != JsonValueKind.Array) return Verdict.Failed;
    var rows = new Check[input.GetArrayLength()];
    var i = 0;
    foreach (var row in input.EnumerateArray())
    {
        if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3 ||
            row[0].ValueKind != JsonValueKind.String || row[1].ValueKind != JsonValueKind.String ||
            row[2].ValueKind != JsonValueKind.Number || !row[2].TryGetInt32(out var code))
            return Verdict.Failed;
        rows[i++] = new(row[0].GetString()!, row[1].GetString()!, code);
    }
    return Gate.Decide(rows);
}

static string Encode(Verdict verdict) => verdict switch
{
    Verdict.Pass => "pass/0",
    Verdict.Block => "block/1",
    Verdict.Review => "review/3",
    _ => "check-failed/2"
};

var batch = args is ["--batch"];
if (!batch && args.Length != 0) return 2;
try
{
    while (Console.ReadLine() is { } line)
    {
        using var doc = JsonDocument.Parse(line);
        var input = doc.RootElement;
        if (!batch)
        {
            var verdict = ReadCase(input);
            Console.WriteLine(Encode(verdict));
            return (int)verdict;
        }
        if (input.ValueKind != JsonValueKind.Array) return 2;
        Console.WriteLine(string.Join(" ", input.EnumerateArray().Select(x => Encode(ReadCase(x)))));
    }
    return batch ? 0 : 2;
}
catch (Exception ex) when (ex is JsonException or InvalidOperationException)
{
    return 2;
}
