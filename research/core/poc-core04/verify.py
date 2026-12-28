"""Run the seven real checks. Only normalized, reproducible observations enter the snapshot."""

import json
import shutil
import subprocess
import sys
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
GATE = ROOT / "research/fcis/poc-13"
DLL = HERE / "Host/bin/Release/net11.0/Host.dll"
EXIT = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
SLOTS = ["backend", "frontend", "database", "rest", "grpc", "sse", "ws"]


def require(ok, detail):
    if not ok:
        raise RuntimeError(detail)


def scan(path, expected, status):
    run = subprocess.run(
        ["dotnet", DLL, path], cwd=HERE, capture_output=True, timeout=600
    )
    require(not run.stderr, run.stderr[:800])
    doc = json.loads(run.stdout)
    require(
        (doc["status"], doc["exit"], run.returncode)
        == (status, EXIT[status], EXIT[status]),
        str(doc)[:1500],
    )
    rows = doc["results"]
    if expected is None:
        require(not rows and doc["reason"].startswith("SPEC"), doc)
        return doc["reason"]
    require(
        doc["manifestSha256"] == sha256(path.read_bytes()).hexdigest(), "wrong manifest"
    )
    require([r["check"]["slot"] for r in rows] == SLOTS, "missing or reordered result")
    for row, verdict in zip(rows, expected, strict=True):
        require(
            row["check"]["status"] == verdict and row["check"]["exit"] == EXIT[verdict],
            row,
        )
        require(bool(row["failure"]) == (verdict == "check-failed"), row)
    return rows


def integration(work):
    original = GATE / "architecture.yaml"
    rows = scan(original, ["pass"] * 7, "pass")
    baseline = json.loads((GATE / "results/evidence.json").read_text())["baseline"]
    for observed, recorded in zip(rows, baseline["results"], strict=True):
        require(
            observed["check"]["slot"] == recorded["check"]
            and observed["evidence"] == recorded["evidence"],
            observed,
        )
    print("All seven live evidence objects match POC-13.", flush=True)

    # Only mutate disposable copies. Keep all paths relative to the same trusted checkout.
    scratch = work.relative_to(ROOT)
    manifest = work / "gate.yaml"
    manifest.write_text(original.read_text() + "checks: {}\n")
    invalid = scan(manifest, None, "check-failed")
    demo = work / "Demo"
    shutil.copytree(
        ROOT / "research/fcis/poc-04/Demo", demo, ignore=shutil.ignore_patterns("obj", "bin", ".work")
    )
    project = demo / "Core/Core.csproj"
    drop = """<Target Name="Drop" BeforeTargets="CoreCompile"><ItemGroup>
        <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'Purity'" />
        </ItemGroup></Target>"""
    project.write_text(project.read_text().replace("</Project>", drop + "</Project>"))
    price = work / "price.ts"
    price.write_text("export function cents(n: number) { return n + Date.now(); }\n")
    capture = work / "event.sse"
    capture.write_text("event: order.created\ndata: {}\n")
    doc = yaml.safe_load(original.read_text())
    checks = doc["checks"]
    checks["backend"]["root"] = str(scratch / "Demo")
    checks["frontend"]["source"] = str(scratch / "price.ts")
    checks["database"]["layer"] = "Core"
    checks["sse"]["capture"] = str(scratch / "event.sse")
    checks["ws"]["action"] = "send"
    manifest.write_text(yaml.safe_dump(doc))
    mixed = scan(
        manifest,
        ["check-failed", "block", "block", "pass", "pass", "review", "block"],
        "check-failed",
    )
    codes = sorted({d["id"] for d in mixed[0]["evidence"]["diagnostics"]})
    require("AR006" in codes, mixed[0])
    require(mixed[6]["evidence"]["reason"] == "direction", mixed[6])
    print("Missing Purity produced AR006. Six sibling results retained.", flush=True)
    return dict(
        baseline=[
            dict(check=r["check"], plugin=r["plugin"], covered=r["covered"])
            for r in rows
        ],
        mixed=[r["check"] for r in mixed],
        missingAnalyzer=codes,
        invalidManifest=invalid,
    )


def main():
    subprocess.run(
        ["dotnet", "restore", "Tests", "--locked-mode"], cwd=HERE, check=True
    )
    subprocess.run(
        ["dotnet", "build", "Tests", "--no-restore", "-c", "Release", "-m:1"],
        cwd=HERE,
        check=True,
    )
    tests = subprocess.run(
        ["dotnet", HERE / "Tests/bin/Release/net11.0/ProtocolTests.dll"],
        cwd=HERE,
        check=True,
        stdout=subprocess.PIPE,
        text=True,
    )
    probes = json.loads(tests.stdout)
    print(len(probes), "protocol probes passed", flush=True)
    with TemporaryDirectory(dir=HERE) as tmp:
        result = integration(Path(tmp))
    result["probes"] = probes
    target = HERE / "results/evidence.json"
    if sys.argv[1:] == ["--record"]:
        target.write_text(json.dumps(result, indent=2, sort_keys=True) + "\n")
    else:
        require(
            result == json.loads(target.read_text()),
            "Snapshot differs. Inspect changes before recording.",
        )


if __name__ == "__main__":
    main()
