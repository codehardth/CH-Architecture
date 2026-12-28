using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Architecture.Plugins;
using Architecture.Policy;
using Architecture.Reader;
using Architecture.Specification;
using YamlDotNet.Core;

static int Emit(Decision decision, string? manifestSha256, List<Result> results)
{
    var (status, exit, source, reason) = decision switch
    {
        Pass => ("pass", 0, null, null),
        Review r => ("review", 3, r.Source, r.Reason),
        Block b => ("block", 1, b.Source, b.Reason),
        CheckFailed f => ("check-failed", 2, f.Source, f.Reason)
    };
    Console.WriteLine(JsonSerializer.Serialize(new { status, exit, source, reason, manifestSha256, results },
        JsonSerializerOptions.Web));
    return exit;
}

if (args.Length != 1) return Emit(new CheckFailed("manifest", "usage"), null, []);
GateV1 spec;
string hash;
try
{
    using var file = File.OpenRead(args[0]);
    var bytes = new byte[65537];
    int length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
    if (length == bytes.Length) return Emit(new CheckFailed("manifest", "SPEC000"), null, []);
    hash = Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, length)));
    spec = Binding.Gate(Node.Parse(new UTF8Encoding(false, true).GetString(bytes, 0, length).TrimStart('\uFEFF')));
}
catch (SpecError e) { return Emit(new CheckFailed(e.Path, e.Code), null, []); }
catch (YamlException) { return Emit(new CheckFailed("manifest", "SPEC001"), null, []); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
{
    return Emit(new CheckFailed("manifest", "SPEC000"), null, []);
}

var results = new List<Result>();
foreach (var job in Registry.Plan(spec)) results.Add(await Transport.Run(job, hash));
var decision = Engine.Decide(spec, results.Select(r => r.Check).ToImmutableArray());
return Emit(decision, hash, results);
