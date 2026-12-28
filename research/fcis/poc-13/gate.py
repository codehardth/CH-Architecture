"""One manifest for seven mandatory checks. Run only on trusted checkouts."""

from pathlib import Path
import hashlib, json, subprocess, sys, tempfile, yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
SLOTS = {
    "backend": {"root", "policy"},
    "frontend": {"source", "policy"},
    "database": {"source", "policy", "layer"},
    "rest": {"candidate", "response"},
    "grpc": {"baseline", "candidate", "policy"},
    "sse": {"contract", "capture", "address", "action"},
    "ws": {"contract", "capture", "address", "action"},
}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


class Unique(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        result = super().construct_mapping(node, deep)
        require(len(result) == len(node.value), "duplicate key")
        return result


def parse(text):
    doc = yaml.load(text, Loader=Unique)
    require(
        isinstance(doc, dict)
        and set(doc) == {"version", "checks"}
        and type(doc["version"]) is int
        and doc["version"] == 1,
        "expected version 1 and checks",
    )
    specs = doc["checks"]
    require(
        isinstance(specs, dict) and set(specs) == set(SLOTS), "missing or unknown check"
    )
    for name, keys in SLOTS.items():
        cfg = specs[name]
        require(
            isinstance(cfg, dict)
            and set(cfg) == keys
            and all(isinstance(v, str) and v.strip() for v in cfg.values()),
            "invalid " + name + " configuration",
        )
        if "action" in cfg:
            require(cfg["action"] in ("send", "receive"), "invalid direction")
    return specs


def resolve(value):
    p = (ROOT / value).resolve(strict=True)
    require(
        p.is_relative_to(ROOT) and p.relative_to(ROOT).as_posix() == value,
        "noncanonical input",
    )
    return p


def run(cmd, cwd=HERE, data=None, timeout=120):
    r = subprocess.run(cmd, cwd=cwd, input=data, capture_output=True, timeout=timeout)
    return r.returncode, r.stdout.decode(), r.stderr.decode(errors="replace")


def decode(result, required):
    rc, out, err = result
    if not out:
        raise ValueError("no JSON output, exit " + str(rc) + " " + err[:260])
    row = json.loads(out)
    status = row["status"]
    require(status in CODES and CODES[status] == rc, "exit code mismatch")
    if status != "check-failed":
        require(required <= row.keys(), "missing engine evidence")
    return status, row


def grpc(paths, policy, work):
    binary = ROOT / "research/fcis/poc-10/node_modules/.bin/buf"
    require(
        policy["version"] == 1
        and set(policy["requiredClients"]) == {"connectGrpcWeb", "grpcWebText"}
        and policy["block"] == "WIRE_JSON"
        and policy["review"] == "FILE"
        and set(policy["blockRules"]) == {"RPC_NO_DELETE", "SERVICE_NO_DELETE"},
        "unsupported Buf profile",
    )
    for name in ["baseline", "candidate"]:
        folder = work / name
        folder.mkdir()
        (folder / "orders.proto").write_bytes(paths[name].read_bytes())
        rc, _, err = run(
            [
                binary,
                "build",
                ".",
                "--as-file-descriptor-set",
                "-o",
                work / (name + ".json"),
            ],
            folder,
        )
        require(rc == 0, "invalid proto " + err[:200])
    # Imported files come first in the descriptor set, so select ours by name.
    (current,) = [
        f
        for f in json.loads((work / "candidate.json").read_text())["file"]
        if f["name"] == "orders.proto"
    ]
    services = current.get("service", [])
    missing = policy["service"] not in [
        current.get("package", "") + "." + s["name"] for s in services
    ]
    unsupported = [
        s["name"] + "." + m["name"]
        for s in services
        for m in s.get("method", [])
        if m.get("clientStreaming")
    ]
    diffs = {}
    for category in [policy["block"], policy["review"]]:
        config = json.dumps({"version": "v2", "breaking": {"use": [category]}})
        rc, out, err = run(
            [
                binary,
                "breaking",
                ".",
                "--against",
                work / "baseline",
                "--config",
                config,
                "--error-format=json",
            ],
            work / "candidate",
        )
        issues = [json.loads(line) for line in out.splitlines()]
        require(
            rc == (100 if issues else 0)
            and all(i.get("type") and i.get("message") for i in issues),
            "invalid Buf diff " + err[:200],
        )
        diffs[category] = issues
    block = (
        missing
        or unsupported
        or diffs["WIRE_JSON"]
        or any(x["type"] in policy["blockRules"] for x in diffs["FILE"])
    )
    return ("block" if block else "review" if diffs["FILE"] else "pass"), dict(
        diffs=diffs, missingService=missing, unsupported=unsupported
    )


def execute(name, cfg, work):
    p = {
        k: resolve(v) for k, v in cfg.items() if k not in ("action", "address", "layer")
    }
    if name == "backend":
        status, row = decode(
            run(
                [
                    sys.executable,
                    "gate.py",
                    "--root",
                    p["root"],
                    "--policy",
                    p["policy"],
                    "--json",
                ],
                ROOT / "research/fcis/poc-04",
                timeout=240,
            ),
            {"diagnostics", "coverage"},
        )
        if status == "pass":
            require(
                row["buildExit"] == 0
                and not row["skipped"]
                and not row["diagnostics"]
                and set(row["coverage"]) == {"Core", "Shell", "Infrastructure"}
                and all(c["policyMatched"] for c in row["coverage"].values())
                and "FC012" in row["coverage"]["Core"]["rules"],
                "incomplete build",
            )
        return status, row
    if name == "rest":
        require(
            isinstance(json.loads(p["response"].read_bytes()), dict),
            "expected JSON response object",
        )
        return decode(
            run(
                [
                    "node",
                    "run.mjs",
                    "--candidate",
                    p["candidate"],
                    "--response",
                    p["response"],
                ],
                ROOT / "research/fcis/poc-09",
            ),
            {"hash", "wire", "diff", "compiler", "watch"},
        )
    if name in ("sse", "ws"):
        return decode(
            run(
                [
                    "node",
                    "check.mjs",
                    p["contract"],
                    name,
                    cfg["address"],
                    cfg["action"],
                ],
                ROOT / "research/fcis/poc-11",
                p["capture"].read_bytes(),
            ),
            {"reason"},
        )
    policy = yaml.load(p["policy"].read_text(), Loader=Unique)
    if name == "frontend":
        return decode(
            run(
                ["node", "frontend.mjs", p["source"]], data=json.dumps(policy).encode()
            ),
            {"visited", "findings"},
        )
    if name == "grpc":
        return grpc(p, policy, work)
    require(
        name == "database"
        and policy["version"] == 1
        and cfg["layer"] in policy["layers"],
        "invalid database layer",
    )
    source = p["source"].read_text()
    require(source.strip(), "empty database input")
    payload = dict(
        policy=policy, cases={"target": dict(source=source, layer=cfg["layer"])}
    )
    input_path = work / "input.json"
    output = work / "output.json"
    input_path.write_text(json.dumps(payload))
    rc, _, err = run(["node", ROOT / "research/database/poc-db01/inspect.mjs", input_path, output])
    require(rc == 0, "DB compilation failed " + err[:240])
    hits = json.loads(output.read_text())["target"]
    require(
        isinstance(hits, list)
        and all(i["rule"] in {"DB001", "DB002", "DB001U"} for i in hits),
        "invalid DB output",
    )
    return (
        "block"
        if any(i["rule"] != "DB001U" for i in hits)
        else "review" if hits else "pass"
    ), dict(findings=hits)


def check(name, cfg):
    try:
        with tempfile.TemporaryDirectory() as folder:
            status, evidence = execute(name, cfg, Path(folder))
    except (
        ValueError,
        TypeError,
        AttributeError,
        IndexError,
        KeyError,
        OSError,
        subprocess.SubprocessError,
        yaml.YAMLError,
    ) as exc:
        status, evidence = "check-failed", {"error": str(exc)[:500]}
    return dict(check=name, status=status, inputs=cfg, evidence=evidence)


def decide(rows):
    if [r["check"] for r in rows] != list(SLOTS):
        return "check-failed"
    statuses = {r["status"] for r in rows}
    if not statuses <= CODES.keys():
        return "check-failed"
    return next(k for k in ("check-failed", "block", "review", "pass") if k in statuses)


def evaluate(path):
    try:
        data = path.read_bytes()
        specs = parse(data)
    except (
        ValueError,
        TypeError,
        KeyError,
        IndexError,
        AttributeError,
        OSError,
        yaml.YAMLError,
    ) as exc:
        return dict(status="check-failed", error=str(exc)[:500], results=[])
    rows = [check(k, specs[k]) for k in SLOTS]
    return dict(
        status=decide(rows),
        manifestSha256=hashlib.sha256(data).hexdigest(),
        results=rows,
    )


if __name__ == "__main__":
    if len(sys.argv) > 2:
        sys.exit(2)
    result = evaluate(
        Path(sys.argv[1]) if len(sys.argv) == 2 else HERE / "architecture.yaml"
    )
    print(json.dumps(result, indent=2))
    sys.exit(CODES[result["status"]])
