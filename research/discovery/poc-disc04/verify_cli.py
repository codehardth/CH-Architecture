"""Black-box checks for the two offline, count-only interfaces."""
import copy
import json
import subprocess
from pathlib import Path

fixture = Path("fixtures/declared.json")
source = json.loads(fixture.read_text())
secret = "CANARY-do-not-report"
checks = 0


def run(label, document, exit_code, changes=(), issues=(), compare=True):
    global checks
    command = ["dotnet", "bin/Release/net10.0/Disc04.dll"]
    command += ["--compare", str(fixture)] if compare else ["--inspect"]
    raw = document if isinstance(document, str) else json.dumps(document)
    process = subprocess.run(command, input=raw, capture_output=True, text=True, timeout=15)
    assert process.returncode == exit_code, (label, process.returncode)
    assert not process.stderr and secret not in process.stdout, label
    result = json.loads(process.stdout)
    assert result["verdict"] == ["Pass", "Block", "CheckFailed", "Review"][exit_code], label
    assert result.get("changes", []) == list(changes), label
    assert result["issues"] == list(issues), label
    assert set(result) <= {"verdict", "issues", "changes", "bindings", "exchanges", "queues", "policies"}
    if exit_code != 2:
        for kind in ("bindings", "exchanges", "queues", "policies"):
            assert result[kind] == len(document[kind]), (label, kind)
    checks += 1


def change(path, value):
    obj = copy.deepcopy(source)
    node = obj
    for key in path[:-1]:
        node = node[key]
    node[path[-1]] = value
    return obj


run("inspect", source, 0, compare=False)
run("compare", source, 0)
run("array order", {key: value[::-1] if isinstance(value, list) else value for key, value in source.items()}, 0)
partial = copy.deepcopy(source)
for entry in partial["exchanges"]:
    del entry["internal"]
run("omitted internal flag", partial, 3, issues=["UnknownInternal"])
run("inspection with missing exchange evidence", partial, 3, issues=["UnknownInternal"], compare=False)
partial["exchanges"][0]["durable"] = False
run("known exchange change plus missing flag", partial, 1, ["ExchangeChanged"], ["UnknownInternal"])
incomplete = change(["queues", 0, "arguments"], {})
run("inherit default type", incomplete, 0)
del incomplete["default_queue_type"]
run("missing type and default", incomplete, 3, issues=["QueueType"])
incomplete["queues"][0]["durable"] = False
run("known queue change plus missing type", incomplete, 1, ["QueueChanged"], ["QueueType"])
run("policy redirect", change(["policies", 0, "definition", "dead-letter-routing-key"], "hold"),
    1, ["DeadLetterChanged"])
run("unroutable key", change(["policies", 0, "definition", "dead-letter-routing-key"], secret),
    3, issues=["UnresolvedDeadLetter"], compare=False)
run("comparison with dangling target", change(["policies", 0, "definition", "dead-letter-exchange"], secret),
    1, ["DeadLetterChanged"], ["UnresolvedDeadLetter"])
run("binding", change(["bindings", 0, "routing_key"], secret), 1, ["ExtraBinding", "MissingBinding"])
run("wrong host", change(["original_vhost_name"], secret), 2, issues=["ScopeMismatch"])
run("duplicate row", change(["queues"], source["queues"] * 2), 2, issues=["InvalidDefinition"])
run("private metadata", change(["metadata"], {"description": secret}), 0)
run("unsupported queue argument", change(["queues", 0, "arguments", secret], 3), 3, issues=["QueueArguments"])
run("unsupported binding", change(["bindings", 0, "arguments", secret], secret), 3, issues=["BindingArguments"])
run("unknown exchange feature", change(["exchanges", 0, "arguments", "alternate-exchange"], secret),
    3, issues=["ExchangeArguments"])
run("policy type", change(["policies", 0, "apply-to"], "all"), 3, issues=["PolicyScope"])
run("unsupported policy field", change(["policies", 0, "definition", secret], 2), 3, issues=["PolicyDefinition"])
run("operator policy", change(["parameters"], [{"component": "operator_policy", "name": secret, "value":
    {"pattern": "^stock$", "definition": {"message-ttl": 1000}, "priority": 0, "apply-to": "queues"}}]),
    3, issues=["OperatorPolicy"])
run("shovel", change(["parameters"], [{"component": "shovel", "name": secret, "value": {"src-queue": "dead"}}]),
    3, issues=["RuntimeParameter"])
run("virtual host limits", change(["parameters"], [{"component": "vhost-limits", "name": "limits",
    "value": {"max-queues": 50}}]), 0)
run("bindings that differ by arguments", change(["bindings"], source["bindings"] +
    [{**source["bindings"][0], "arguments": {"x-match": value}} for value in ("all", "any")]),
    3, issues=["BindingArguments"])
run("dead-letter exchange without a queue", change(["policies", 0, "definition"], {"dead-letter-exchange": "idle"}) |
    {"exchanges": source["exchanges"] + [{**source["exchanges"][2], "name": "idle"}]},
    3, issues=["UnresolvedDeadLetter"], compare=False)
run("unknown pattern", change(["policies", 0, "pattern"], "(stock|audit)"), 3, issues=["PolicyPattern"])
run("empty pattern", change(["policies", 0, "pattern"], ""), 3, issues=["PolicyPattern"])
run("exclusive queue", change(["queues", 0, "exclusive"], True), 3, issues=["ExclusiveQueue"])
run("tie", change(["policies"], source["policies"] + [{**source["policies"][0], "name": secret}]),
    3, issues=["PolicyTie"])
run("known mismatch with a gap", change(["bindings", 0, "arguments", secret], "x") | {"exchanges":
    change(["exchanges", 0, "internal"], True)["exchanges"]}, 1, ["ExchangeChanged"], ["BindingArguments"])

for key in ("bindings", "queues", "exchanges", "policies", "parameters", "original_vhost_name", "rabbitmq_definition_format"):
    run("missing " + key, {k: v for k, v in source.items() if k != key}, 2, issues=["InvalidInput"])
for label, invalid in [
    ("malformed", '{"' + secret + '":'),
    ("duplicate key", '{"queues":[],' + json.dumps(source)[1:]),
    ("cluster format", change(["rabbitmq_definition_format"], "cluster")),
    ("control character", change(["queues", 0, "name"], "stock\n" + secret)),
    ("mixed host", change(["queues", 0, "vhost"], secret)),
    ("cluster export", source | {"vhosts": []}),
    ("wrong type", change(["queues", 0, "durable"], secret)),
    ("mistyped binding", change(["bindings", 0, "destination_type"], secret)),
    ("null key", change(["policies", 0, "definition", "dead-letter-routing-key"], None)),
    ("contradictory type", change(["queues", 0, "type"], "quorum")),
    ("invalid priority", change(["policies", 0, "priority"], 2 ** 40)),
]:
    run(label, invalid, 2, issues=["InvalidInput"], compare=False)

print(f"Verified {checks} offline interface checks")
