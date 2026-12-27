"""Run one full pass, then re-run each changed adapter on real mutated input."""

import json, shutil, sys, tempfile
from pathlib import Path
from gate import HERE, ROOT, SLOTS, check, decide, parse, evaluate, require


def run(work):
    manifest = HERE / "architecture.yaml"
    specs = parse(manifest.read_bytes())
    first = evaluate(manifest)
    require(first["status"] == "pass", str(first))
    rows = first["results"]
    evidence = []

    def record(name, results, expected):
        actual = decide(results)
        require(actual == expected, f"{name}: {actual} {results}")
        evidence.append(
            dict(
                case=name,
                status=actual,
                checks={r["check"]: r["status"] for r in results},
            )
        )
        print(name, actual, flush=True)

    record("baseline", rows, "pass")
    variants = {}

    def probe(name, slot, status, **changes):
        cfg = {**specs[slot], **changes}
        row = check(slot, cfg)
        require(row["status"] == status, f"{name}: {row}")
        variants[name] = row
        record(name, [row if r["check"] == slot else r for r in rows], status)
        return row["evidence"]

    def write(name, text):
        file = work / name
        file.write_text(text)
        return file.relative_to(ROOT).as_posix()

    demo = work / "Demo"
    shutil.copytree(
        ROOT / "poc-04/Demo", demo, ignore=shutil.ignore_patterns("bin", "obj", ".work")
    )
    cs = demo / "Core/Orders.cs"
    cs.write_text(
        cs.read_text().replace(
            "if (order.AmountInCents <= 0)",
            "_ = System.DateTime.UtcNow;\n        if (order.AmountInCents <= 0)",
        )
    )
    be = probe("core-clock", "backend", "block", root=demo.relative_to(ROOT).as_posix())
    require(any(x["id"] == "FC012" for x in be["diagnostics"]), "expected FC012")
    src = (HERE / "price.ts").read_text().replace("Math.round(value)", "Date.now()")
    fe = probe("frontend-clock", "frontend", "block", source=write("clock.ts", src))
    require(fe["findings"][0]["path"] == ["cents", "round"], "missing call chain")
    probe(
        "frontend-callback",
        "frontend",
        "review",
        source=write("opaque.ts", "export function price(fn:()=>number){return fn();}"),
    )
    probe(
        "typescript-error",
        "frontend",
        "check-failed",
        source=write("bad.ts", "export function x( {"),
    )
    db = probe("postgres-in-core", "database", "block", layer="Core")
    require(
        {"DB001", "DB002"} <= {x["rule"] for x in db["findings"]}, "driver not resolved"
    )
    probe(
        "db-indirect",
        "database",
        "review",
        layer="Core",
        source=write("dispatch.ts", "export function read(f:()=>number){return f()}"),
    )
    rest = probe(
        "rest-provider-drift",
        "rest",
        "block",
        response=write("bad.json", '{"id":"o-7","amount":-1,"status":"accepted"}'),
    )
    require(rest["wire"][0]["step"] == "provider-drift", "wire witness lost")
    probe(
        "rest-rename-unused-id",
        "rest",
        "pass",
        candidate=write(
            "change.yaml",
            (HERE / "orders.yaml").read_text().replace("placeOrder", "submitOrder"),
        ),
    )
    used = probe(
        "rest-rename-consumed-id",
        "rest",
        "block",
        candidate=write(
            "lookup.yaml",
            (HERE / "orders.yaml").read_text().replace("readOrder", "fetchOrder"),
        ),
    )
    require(used["compiler"][0]["code"] == "TS2339", "missing TypeScript witness")
    proto = (HERE / "orders.proto").read_text()
    for name, old, new, verdict in [
        ("rpc-deleted", "rpc Export(Query) returns (Order);", "", "block"),
        ("rpc-client-stream", "rpc Export(Query)", "rpc Export(stream Query)", "block"),
        ("rpc-invalid", "string title = 1;", "string title = 2;", "check-failed"),
        (
            "rpc-file-option",
            "package orders.v1;",
            'package orders.v1;\noption java_package = "shop";',
            "review",
        ),
    ]:
        probe(
            name,
            "grpc",
            verdict,
            candidate=write(name + ".proto", proto.replace(old, new)),
        )
    probe("sse-wrong-way", "sse", "block", action="receive")
    probe("sse-truncated", "sse", "review", capture=write("partial.sse", "data: {"))
    probe("sse-missing", "sse", "check-failed", capture="poc-13/absent.sse")
    probe("ws-wrong-way", "ws", "block", action="send")
    probe(
        "ws-extra",
        "ws",
        "block",
        capture=write(
            "extra.json", '{"event":"order.subscribe","data":{"id":"1","extra":1}}'
        ),
    )

    def mix(name, expected, *keys):
        changed = {variants[k]["check"]: variants[k] for k in keys}
        record(name, [changed.get(r["check"], r) for r in rows], expected)

    mix("block-over-review", "block", "frontend-callback", "ws-extra")
    mix(
        "failure-with-block-and-review",
        "check-failed",
        "sse-missing",
        "core-clock",
        "frontend-callback",
    )
    return {"baseline": first, "scenarios": evidence}


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(dir=HERE) as tmp:
        report = run(Path(tmp))
    target = HERE / "results/evidence.json"
    data = json.dumps(report, indent=2, sort_keys=True) + "\n"
    if sys.argv[1:] == ["--write"]:
        target.write_text(data)
    else:
        require(target.read_text() == data, "stale evidence")
