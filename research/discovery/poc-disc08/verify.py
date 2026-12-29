"""Exercise --compare with DISC01 wire documents. Report counts, never identities."""
import copy
import json
from pathlib import Path
import subprocess

graph = json.loads(Path("../poc-disc01/results/graph.json").read_text())
count = 0


def check(value, expected):
    global count
    run = subprocess.run(["dotnet", "bin/Release/net10.0/Disc08.dll", "--compare"],
                         input=json.dumps(value), capture_output=True, text=True, timeout=30)
    data = json.loads(run.stdout)
    if (run.returncode != expected or run.stderr or set(data) - {"verdict", "changes", "issues"}
            or data["verdict"] != ["Stable", "Changed", "CheckFailed", "Review"][expected]):
        raise RuntimeError(f"Unexpected CLI result for control {count}")
    count += 1


check([graph, graph], 0)
changed = copy.deepcopy(graph)
changed["facts"] = [f for f in changed["facts"] if f["relation"] != "Assigned"]
check([graph, changed], 1)
next(x for x in changed["sources"] if x["provider"] == "Keycloak")["coverage"] = "Partial"
check([graph, changed], 3)
for invalid in [[], [graph], [graph, None], [graph, {}], [graph, graph | {"schema": "other"}],
                [graph, graph | {"dataset": "unknown"}], [graph, graph | {"facts": [None]}],
                [graph, graph | {"sources": []}], [graph, graph | {"unknown": True}]]:
    check(invalid, 2)
print(f"DISC08 verified {count} CLI controls")
