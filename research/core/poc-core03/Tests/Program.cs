using System.Collections.Immutable;
using System.Text.Json;
using Architecture.Policy;
using Architecture.Specification;

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var policy = new FcisV1(
    new("c", "X.Core", "X.Core", Edges.None, Edges.None),
    new("i", "X.Infrastructure", "X.Infrastructure", Edges.Core, Edges.None),
    new("s", "X.Shell", "X.Shell", Edges.Core | Edges.Infrastructure, Edges.Core),
    Immutability.Enforced, new(Matching.Required, false, false, false),
    new("X.Core.Decide", "X.Core.Result", Representation.Data), Unresolved.Review);
var clean = new Graph(Edges.None, Edges.None, Edges.Core);
var evidence = new Evidence(clean, clean, [new("FC012U", "warning")]);
var snapshot = JsonSerializer.Serialize(new { policy, evidence });
var first = Engine.Decide(policy, evidence);
var strict = Engine.Decide(policy with { Unresolved = Unresolved.Block }, evidence);
var retry = Engine.Decide(policy, evidence);
Require(first is Review && strict is Block && Equals(first.Value, retry.Value), "FCIS retry");
Require(snapshot == JsonSerializer.Serialize(new { policy, evidence }), "FCIS mutation");

// Independent transitive closure oracle for all 2^9 directed graphs, including self-edges.
int cyclic = 0;
for (var mask = 0; mask < 512; mask++)
{
    bool[,] reach = new bool[3, 3];
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            reach[i, j] = (mask & (1 << (3 * i + j))) != 0;
    for (int k = 0; k < 3; k++)
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                reach[i, j] |= reach[i, k] && reach[k, j];
    bool cycle = reach[0, 0] || reach[1, 1] || reach[2, 2];
    if (cycle) cyclic++;
    var references = new Graph((Edges)(mask & 7), (Edges)((mask >> 3) & 7), (Edges)(mask >> 6));
    var result = Engine.Decide(policy, new Evidence(references, clean, []));
    Require((result is Block { Reason: "AR002" }) == cycle, $"Graph mismatch at {mask}");
}
Require(cyclic == 487, "Missing cycle cases");

var gate = new GateV1(new("root", "policy"), new("source", "policy"),
    new("source", "policy", Layer.Infrastructure), new("candidate", "response"),
    new("baseline", "candidate", "policy"), new("a", "b", "/events", Direction.Send),
    new("a", "b", "/socket", Direction.Receive));
ImmutableArray<Check> rows = [new("backend", "review", 3), new("frontend", "block", 1),
    new("database", "pass", 0), new("rest", "block", 1), new("grpc", "pass", 0),
    new("sse", "pass", 0), new("ws", "pass", 0)];
var before = JsonSerializer.Serialize(new { gate, rows });
var decision = Engine.Decide(gate, rows);
Require(decision is Block { Source: "frontend" }, "First strongest cause");
Require(Engine.Decide(gate, rows.SetItem(6, new("ws", "check-failed", 2)))
    is CheckFailed { Source: "ws" }, "Failure after block");
Require(Equals(decision.Value, Engine.Decide(gate, rows).Value), "Gate retry");
Require(before == JsonSerializer.Serialize(new { gate, rows }), "Gate mutation");
var broken = rows.SetItem(0, new("backend", "check-failed", 2)).SetItem(1, new("ws", "pass", 0));
Require(Engine.Decide(gate, broken) is CheckFailed { Source: "backend" }, "First failure wins");
Console.WriteLine("512 graphs, 487 cyclic. Both decision paths stable across retries.");
