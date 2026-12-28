"""Optional cross-check against POC-05. Only compile the C# fixtures."""

import json
from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parent
scan = root.parents[1] / "poc-05" / "scan.py"
process = subprocess.run(
    [sys.executable, scan, "--policy", root / "policy.yaml", "--json"],
    cwd=scan.parent,
    text=True,
    stdout=subprocess.PIPE,
)
result = json.loads(process.stdout)
if process.returncode != 1 or result["status"] != "block":
    raise SystemExit(result)
entries = result["entries"]
actual = {name: row["status"] for name, row in entries.items()}
if actual != {"describe": "pass", "read": "block", "write": "block", "store": "review"}:
    raise SystemExit(actual)
for key, method in [("read", "ExecuteScalar"), ("write", "ExecuteNonQuery")]:
    if not any(
        item["id"] == "FC012" and method in item["detail"]
        for item in entries[key]["issues"]
    ):
        raise SystemExit(entries[key])
print(actual)
