using System.Text.Json;
using System.Text.Json.Serialization;
using Architecture.Policy;
using Architecture.Specification;

namespace Architecture.Plugins;

internal sealed record Plugin(string Id, string Executable, string[] Arguments, string? WorkingDirectory = null);
internal sealed record Job(string Slot, Plugin Plugin, string[] Required, object Inputs,
    Action<string, string, JsonElement>? VerifyEvidence = null, int OutputLimit = 1024 * 1024);

internal static class Registry
{
    // Only trusted host code selects processes. YAML is data.
    private static readonly Plugin Gate = new("ch.gates", "python3", ["-I", "plugins/gates.py"]);
    private static readonly Plugin Streams = new("ch.streams", "node", ["plugins/streams.mjs"]);

    public static Job[] Plan(GateV1 spec) =>
    [
        new("backend", Gate, ["layers", "unions", "purity"], spec.Backend),
        new("frontend", Gate, ["ts-purity", "module-scope"], spec.Frontend),
        new("database", Gate, ["driver-access"], spec.Database),
        new("rest", Gate, ["openapi-diff", "wire", "client"], spec.Rest),
        new("grpc", Gate, ["WIRE_JSON", "FILE", "service"], spec.Grpc),
        new("sse", Streams, ["asyncapi", "sse"], spec.Sse),
        new("ws", Streams, ["asyncapi", "ws"], spec.Ws)
    ];
}

internal sealed record Request(string Protocol, string Operation, string Id, string Plugin,
    string Slot, string ManifestSha256, object? Inputs)
{
    public static Request Create(Job job, string hash, string operation) =>
        new("ch.analyzer/1", operation, Guid.NewGuid().ToString("N"), job.Plugin.Id,
            job.Slot, hash, operation == "check" ? job.Inputs : null);

    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, Options);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter<Direction>(JsonNamingPolicy.CamelCase),
            new JsonStringEnumConverter<Layer>() }
    };
}

internal sealed record Response(byte[] Bytes, int Exit);
internal sealed record Result(Check Check, string Plugin, string[] Covered, JsonElement? Evidence, string? Failure);
internal sealed class Rejected(string code) : Exception(code);

internal static class Protocol
{
    public static void Require(bool condition, string code)
    {
        if (!condition) throw new Rejected(code);
    }

    public static bool Exact(JsonElement list, string[] expected) =>
        list.ValueKind == JsonValueKind.Array && list.GetArrayLength() == expected.Length &&
        list.EnumerateArray().Select(x => x.GetString()).Order(StringComparer.Ordinal)
            .SequenceEqual(expected.Order(StringComparer.Ordinal));

    // JsonDocument defers decoding some strings. Reject undecodable evidence before returning a result.
    private static void CheckText(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _ = element.GetString();
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) CheckText(item);
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    _ = property.Name;
                    CheckText(property.Value);
                }
                break;
        }
    }

    private static JsonElement Envelope(Request expected, Response response, params string[] extra)
    {
        using var doc = JsonDocument.Parse(response.Bytes, new JsonDocumentOptions
            { AllowDuplicateProperties = false, MaxDepth = 32 });
        var root = doc.RootElement;
        CheckText(root);
        Require(root.ValueKind == JsonValueKind.Object, "invalid-shape");
        string[] names = ["protocol", "operation", "id", "plugin", "slot", "manifestSha256", .. extra];
        Require(root.EnumerateObject().Select(p => p.Name).ToHashSet().SetEquals(names), "invalid-shape");
        Require(root.GetProperty("protocol").GetString() == expected.Protocol, "version");
        Require(root.GetProperty("operation").GetString() == expected.Operation &&
            root.GetProperty("id").GetString() == expected.Id &&
            root.GetProperty("plugin").GetString() == expected.Plugin &&
            root.GetProperty("slot").GetString() == expected.Slot &&
            root.GetProperty("manifestSha256").GetString() == expected.ManifestSha256, "wrong-request");
        return root.Clone();
    }

    public static void Describe(Job job, Request request, Response response)
    {
        Require(response.Exit == 0, "handshake-exit");
        var root = Envelope(request, response, "capabilities");
        Require(Exact(root.GetProperty("capabilities"), job.Required), "capabilities");
    }

    public static Result Accept(Job job, Request request, Response response)
    {
        var root = Envelope(request, response, "covered", "status", "evidence");
        var status = root.GetProperty("status").GetString();
        int exit = status switch
        {
            "pass" => 0, "block" => 1, "check-failed" => 2, "review" => 3,
            _ => throw new Rejected("unknown-status")
        };
        Require(exit == response.Exit, "exit-mismatch");
        var evidence = root.GetProperty("evidence");
        Require(evidence.ValueKind == JsonValueKind.Object, "missing-evidence");
        var covered = root.GetProperty("covered");
        if (status == "check-failed")
        {
            Require(Exact(covered, []), "invalid-failure");
            return new(new(job.Slot, status, exit), job.Plugin.Id, [], evidence, "plugin-failure");
        }
        Require(Exact(covered, job.Required), "missing-coverage");
        (job.VerifyEvidence ?? Coverage.Verify)(job.Slot, status, evidence);
        return new(new(job.Slot, status, exit), job.Plugin.Id, job.Required, evidence, null);
    }
}
