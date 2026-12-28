"""One request per process. The adapter delegates to the existing POC-13 checks."""

import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "fcis/poc-13"))
import gate

CAPABILITIES = {
    "backend": ["layers", "unions", "purity"],
    "frontend": ["ts-purity", "module-scope"],
    "database": ["driver-access"],
    "rest": ["openapi-diff", "wire", "client"],
    "grpc": ["WIRE_JSON", "FILE", "service"],
}


def main():
    request = json.load(sys.stdin)
    if request["protocol"] != "ch.analyzer/1" or request["plugin"] != "ch.gates":
        return 2
    slot = request["slot"]
    capabilities = CAPABILITIES[slot]
    if request["operation"] == "describe":
        print(json.dumps(dict(request, capabilities=capabilities)))
        return 0
    if request["operation"] != "check":
        return 2
    report = gate.check(slot, request.pop("inputs"))
    status = report["status"]
    print(
        json.dumps(
            dict(
                request,
                status=status,
                evidence=report["evidence"],
                covered=[] if status == "check-failed" else capabilities,
            ),
            allow_nan=False,
        )
    )
    return gate.CODES[status]


if __name__ == "__main__":
    sys.exit(main())
