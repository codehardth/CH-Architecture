"""Exercise the shipped process with the network and database settings absent."""
import copy
import json
import os
from pathlib import Path
import subprocess
import tempfile

samples = json.loads(Path("results/evidence.json").read_text())
w, mt, durable = samples[0], samples[9], samples[8]
secret = "NEVER-ECHO-THIS"
checks = 0
env = {k: v for k, v in os.environ.items() if not k.startswith("DISC05_")}


def check(label, sample, code, changes=(), gaps=(), baseline=None):
    global checks
    cmd = ["dotnet", "bin/Release/net10.0/Disc05.dll"]
    raw = sample if isinstance(sample, str) else json.dumps(sample)
    with tempfile.TemporaryDirectory() as folder:
        if baseline is None:
            cmd += ["--inspect"]
        else:
            ref = Path(folder) / "base.json"
            ref.write_text(json.dumps(baseline))
            cmd += ["--compare", str(ref)]
        p = subprocess.run(cmd, env=env, input=raw, text=True, capture_output=True, timeout=15)
    assert p.returncode == code and not p.stderr and secret not in p.stdout, (label, p.returncode)
    data = json.loads(p.stdout)
    assert data["verdict"] == ["Pass", "Block", "CheckFailed", "Review"][code], label
    assert data["changes"] == list(changes) and data["gaps"] == list(gaps), (label, data)
    assert set(data) <= {"verdict", "changes", "gaps", "routes", "receipts"}, label
    if code != 2:
        assert data["routes"] == len(sample["routes"]) and data["receipts"] == len(sample["receipts"])
    checks += 1


def first(sample, field, **delta):
    result = copy.deepcopy(sample)
    result[field][0].update(delta)
    return result


check("Wolverine", w, 0)
check("legacy processing is unknown", mt, 3, gaps=["UnknownProcessing"])
check("publisher", samples[1], 1, ["PublisherChanged"], baseline=w)
check("renamed queue", samples[2], 1, ["AddedQueue", "RemovedQueue"], baseline=w)
check("changed exchange", samples[3], 1, ["RouteChanged"], baseline=w)
check("handler swap", samples[4], 1, ["HandlerChanged"], baseline=w)
check("fanout", samples[5], 1, ["AddedQueue"], baseline=w)
check("temporary queue", samples[6], 1, ["QueueDurabilityChanged"], baseline=w)
check("buffered without queue drift", samples[7], 1, ["ProcessingChanged"], baseline=w)
check("verified inbox", durable, 0)
check("missing row", durable | {"inboxRow": False}, 1, ["MissingInboxRow"])
check("inbox not probed", durable | {"inboxRow": None}, 3, gaps=["UnverifiedInbox"])
check("contradictory row", w | {"inboxRow": True}, 1, ["UnexpectedInboxRow"])
check("wrong provider", w, 2, gaps=["ScopeMismatch"], baseline=mt)
check("changed legacy consumer", samples[13], 1, ["HandlerChanged"], ["UnknownProcessing"], mt)
check("legacy ordering", mt | {"routes": mt["routes"][::-1]}, 3, gaps=["UnknownProcessing"], baseline=mt)
check("MT cannot invent a processing mode", first(mt, "listeners", mode="Durable"), 2, gaps=["InvalidEvidence"])
check("missing receipt", w | {"receipts": []}, 1, ["MissingReceipt"])
check("duplicate receipt", w | {"receipts": w["receipts"] * 2}, 1, ["DuplicateReceipt"])
check("wrong handler", first(w, "receipts", handler=secret), 1, ["MissingReceipt", "UnexpectedReceipt"])
check("wrong service", first(w, "receipts", service=secret), 1, ["MissingReceipt", "UnexpectedReceipt"])
check("unknown broker destination", first(w, "destinations", queue=secret), 1,
      ["UnmatchedDestination", "UnreachableListener"])
check("queue durability", first(w, "destinations", durable=False), 1, ["QueueDurabilityMismatch"])
check("unmatched wire", w | {"published": w["published"] | {"exchange": secret}}, 1, ["ExchangeMismatch"])
check("absent publication route", w | {"routes": []}, 3, gaps=["UnknownRoute"])
check("cold route missing", w | {"routes": w["routes"][1:]}, 3, gaps=["RouteCoverage"], baseline=w)
check("cold route drift", first(w, "routes", exchange=secret), 1, ["RouteChanged"], baseline=w)
check("empty vs non-empty key", w | {"routingKey": secret}, 1, ["RouteChanged"], baseline=w)
check("unconfirmed receiver", w | {"listeners": [], "receipts": [], "destinations": []}, 3, gaps=["NoListener"])
check("unknown mode", first(w, "listeners", mode="Unknown"), 3, gaps=["UnknownProcessing"], baseline=w)
check("provider gap with known drift", first(mt, "destinations", durable=False), 1,
      ["QueueDurabilityMismatch"], ["UnknownProcessing"])
check("reorder", {k: v[::-1] if isinstance(v, list) else v for k, v in samples[5].items()}, 0, baseline=samples[5])
for field in ["routes", "listeners", "destinations"]:
    check("duplicate " + field, w | {field: w[field] * 2}, 2, gaps=["InvalidEvidence"])
for field in ["publisher", "published", "routes", "listeners", "destinations", "receipts", "inboxRow"]:
    check("missing " + field, {k: v for k, v in w.items() if k != field}, 2, gaps=["InvalidInput"])
for invalid in ('{"' + secret + '":', '{"scenario":"x",' + json.dumps(w)[1:],
                w | {"engine": 0}, w | {"engine": "wolverine"}, w | {"published": None},
                w | {"raw": secret}, w | {"routingKey": None}):
    check("malformed", invalid, 2, gaps=["InvalidInput"])

graph = json.loads(Path("results/graph.json").read_text())
for fact in graph["facts"]:
    origin = fact["origin"]
    assert origin["provider"] == "Wolverine"
    assert origin["file"] == "research/discovery/poc-disc05/results/evidence.json"
    node = samples
    for key in origin["locator"].split("/")[1:]:
        node = node[int(key)] if isinstance(node, list) else node[key]
    assert node is not None
assert "OrderCancelled" not in json.dumps(graph)
print(f"Verified {checks} process checks and {len(graph['facts'])} graph pointers")
