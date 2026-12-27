using System.Text;
using System.Text.Json;
using Architecture.Policy;
using Architecture.Reader;
using Architecture.Shell;
using Architecture.Specification;
using YamlDotNet.Core;

// The only mapping to process exit codes. No catch-all arm for a future union case.
static Outcome Interpret(Decision decision) => decision switch
{
    Pass => new("pass", 0, null, null),
    Review r => new("review", 3, r.Source, r.Reason),
    Block b => new("block", 1, b.Source, b.Reason),
    CheckFailed f => new("check-failed", 2, f.Source, f.Reason)
};

static int Emit(Decision decision)
{
    var outcome = Interpret(decision);
    Console.WriteLine(JsonSerializer.Serialize(outcome, JsonSerializerOptions.Web));
    return outcome.Exit;
}

static Node ReadSpec(string path)
{
    const int limit = 64 * 1024;
    using var file = File.OpenRead(path);
    var bytes = new byte[limit + 1];
    int length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
    if (length > limit) throw new InvalidDataException();
    return Node.Parse(new UTF8Encoding(false, true).GetString(bytes, 0, length).TrimStart('\uFEFF'));
}

static Decision Evaluate(JsonElement input, GateV1? gate, FcisV1? fcis)
{
    try
    {
        return gate is not null
            ? Engine.Decide(gate, EvidenceReader.Checks(input))
            : Engine.Decide(fcis!, EvidenceReader.Report(input));
    }
    catch (Exception ex) when (ex is FormatException or KeyNotFoundException)
    {
        return new CheckFailed("evidence", "invalid-shape");
    }
}

if (args is not (["gate" or "fcis", _] or ["gate", _, "--batch"]))
    return Emit(new CheckFailed("cli", "usage"));

GateV1? gate = null;
FcisV1? fcis = null;
try
{
    var root = ReadSpec(args[1]);
    if (args[0] == "gate") gate = Binding.Gate(root);
    else fcis = Binding.Fcis(root);
}
catch (SpecError e) { return Emit(new CheckFailed(e.Path, e.Code)); }
catch (YamlException) { return Emit(new CheckFailed("spec", "SPEC001")); }
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
{
    return Emit(new CheckFailed("spec", "SPEC000"));
}

try
{
    using var input = JsonDocument.Parse(Console.OpenStandardInput());
    if (args.Length == 2) return Emit(Evaluate(input.RootElement, gate, fcis));
    if (input.RootElement.ValueKind != JsonValueKind.Array)
        return Emit(new CheckFailed("batch", "expected-array"));
    // CORE01 transport for differential tests only. Each item carries its own exit.
    var tokens = input.RootElement.EnumerateArray().Select(item =>
    {
        var outcome = Interpret(Evaluate(item, gate, null));
        return $"{outcome.Status}/{outcome.Exit}";
    });
    Console.WriteLine(string.Join(" ", tokens));
    return 0;
}
catch (JsonException) { return Emit(new CheckFailed("evidence", "invalid-json")); }

internal sealed record Outcome(string Status, int Exit, string? Source, string? Reason);
