"""Independent JSON Schema and process-level checks for the DISC01 example."""
import copy
import json
import subprocess
import tempfile
from pathlib import Path

from jsonschema import Draft202012Validator

schema = json.loads(Path("graph.schema.json").read_text())
Draft202012Validator.check_schema(schema)
validator = Draft202012Validator(schema)
sample = json.loads(Path("results/graph.json").read_text())
validator.validate(sample)


def check(name, change, expected, schema_valid=True):
    graph = copy.deepcopy(sample)
    change(graph)
    if validator.is_valid(graph) != schema_valid:
        raise AssertionError(f"Unexpected schema result for {name}")
    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp) / "input.json"
        path.write_text(json.dumps(graph))
        result = subprocess.run(
            ["dotnet", "bin/Release/net10.0/Disc01.dll", "--inspect", str(path)],
            capture_output=True, text=True, timeout=20
        )
    if result.returncode != expected or "fixture-secret" in result.stdout + result.stderr:
        raise AssertionError(f"Unexpected inspector output for {name}")
    quality = {0: "Complete", 2: "CheckFailed", 3: "Review"}[expected]
    if json.loads(result.stdout)["quality"] != quality:
        raise AssertionError(f"Unexpected quality for {name}")


check("example", lambda g: None, 0)
check("partial source", lambda g: g["sources"][0].update(coverage="Partial"), 3)
check("one expected provider", lambda g: g.update(
    expected=["AspNetCore"], sources=g["sources"][:1],
    facts=[f for f in g["facts"] if f["origin"]["provider"] == "AspNetCore"]), 0)
check("missing authorization evidence", lambda g: g.update(
    facts=[f for f in g["facts"] if f["relation"] not in ("UsesPolicy", "Anonymous")]), 3)
check("unattributed facts", lambda g: g["sources"].pop(), 2)
check("unknown version", lambda g: g.update(schema="ch.discovery/2"), 2, False)
check("unexpected field", lambda g: g.update(secret="fixture-secret"), 2, False)
check("null observation", lambda g: g["facts"].append(None), 2, False)
check("missing location", lambda g: g["facts"][0]["origin"].pop("locator"), 2, False)
check("unknown confidence", lambda g: g["facts"][0]["origin"].update(confidence="Guess"), 2, False)
print("Validated the generated schema and ten CLI outcomes.")
