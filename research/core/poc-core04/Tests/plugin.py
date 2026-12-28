"""Deliberately faulty peer. Only ProtocolTests can select this program."""

import json
from pathlib import Path
import sys
import time

mode = sys.argv[1]
message = json.load(sys.stdin)
slot = message["slot"]
required = {
    "backend": ["layers", "unions", "purity"],
    "frontend": ["ts-purity", "module-scope"],
    "database": ["driver-access"],
    "rest": ["openapi-diff", "wire", "client"],
    "grpc": ["WIRE_JSON", "FILE", "service"],
    "sse": ["asyncapi", "sse"],
    "ws": ["asyncapi", "ws"],
}[slot]
if message["operation"] == "describe":
    message["capabilities"] = required
    if mode == "bad-version":
        message["protocol"] = "ch.analyzer/2"
    if mode == "missing-capability":
        required.pop()
    if mode == "duplicate-capability":
        required[-1] = required[0]
    print(json.dumps(message))
    sys.exit(1 if mode == "handshake-exit" else 0)

message.pop("inputs")
baseline = json.loads(Path("../../fcis/poc-13/results/evidence.json").read_text())["baseline"][
    "results"
]
evidence = next(r["evidence"] for r in baseline if r["check"] == slot)
message.update(covered=required, status="pass", evidence=evidence)
exit_code = 0
if mode == "hang":
    time.sleep(20)
elif mode == "flood":
    sys.stdout.write("!" * 1100000)
    sys.exit()
elif mode == "bad-utf8":
    sys.stdout.buffer.write(b"\xff")
    sys.exit()
elif mode == "invalid-text":
    evidence["note"] = "\ud800"
elif mode == "crash":
    sys.exit(7)
elif mode == "duplicate-key":
    print('{"status":"block",' + json.dumps(message)[1:])
    sys.exit()
elif mode == "extra-output":
    print("{}")
elif mode == "exit-mismatch":
    exit_code = 1
elif mode == "unknown-status":
    message["status"] = "ok"
elif mode == "missing-evidence":
    message["evidence"] = None
elif mode == "missing-coverage":
    message["covered"] = []
elif mode == "wrong-plugin":
    message["plugin"] = "other"
elif mode == "wrong-slot":
    message["slot"] = "frontend"
elif mode == "wrong-operation":
    message["operation"] = "describe"
elif mode == "stale-id":
    message["id"] = "previous"
elif mode == "stale-manifest":
    message["manifestSha256"] = "0" * 64
elif mode == "unknown-field":
    message["override"] = True
elif mode == "no-layer":
    del evidence["coverage"]["Shell"]
elif mode == "skipped":
    evidence["skipped"] = ["Core"]
elif mode == "wrong-policy":
    evidence["coverage"]["Core"]["policyMatched"] = False
elif mode == "lost-telemetry":
    del evidence["coverage"]
elif mode == "duplicate-rule":
    evidence["coverage"]["Core"]["rules"][-1] = "FC012"
elif mode.startswith("drop-"):
    evidence["coverage"]["Core"]["rules"].remove(mode[5:])
elif mode == "failed-build":
    evidence["buildExit"] = 1
elif mode == "hidden-error":
    evidence["diagnostics"] = [dict(id="FC012", severity="error")]
elif mode == "no-core-block":
    message["status"] = evidence["status"] = "block"
    evidence["diagnostics"] = [dict(id="FC012", severity="error")]
    del evidence["coverage"]["Core"]
    evidence["skipped"] = ["Core"]
    exit_code = 1
elif mode in ("cycle", "orphan", "assembly-mismatch", "unbuilt-purity"):
    # POC-04 stops before the build in the first three. A purity finding needs a build.
    recorded = json.loads(Path("../../fcis/poc-04/results/evidence.json").read_text())["cases"]
    evidence = recorded["cycle" if mode == "unbuilt-purity" else mode]
    if mode == "unbuilt-purity":
        evidence["diagnostics"][0]["id"] = "FC012"
    message.update(status="block", evidence=evidence)
    exit_code = 1
elif mode == "no-visit":
    evidence["visited"] = []
elif mode == "hidden-driver":
    evidence["findings"] = [dict(rule="DB001")]
elif mode == "missing-client":
    del evidence["compiler"]
elif mode == "missing-buf":
    del evidence["diffs"]["WIRE_JSON"]
elif mode == "direction":
    evidence["reason"] = "direction"
elif mode == "status-disagreement":
    evidence["status"] = "review"
elif mode == "valid-review":
    evidence.update(status="review", reason="incomplete", payloadOnly=None)
    message["status"] = "review"
    exit_code = 3
elif mode == "valid-block":
    evidence.update(status="block", reason="direction")
    message["status"] = "block"
    exit_code = 1
elif mode == "valid-failure":
    message.update(status="check-failed", covered=[], evidence={"error": "failed"})
    exit_code = 2
elif mode != "valid":
    raise ValueError(mode)
print(json.dumps(message))
sys.exit(exit_code)
