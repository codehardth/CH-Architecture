"""Compare actual process decisions with the existing fixtures. No analyst verdict goes to the CLI."""

from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import runpy
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
FCIS = ROOT / "research/fcis/poc-04"
GATE = ROOT / "research/fcis/poc-13/architecture.yaml"
DLL = HERE / "Shell/bin/Release/net11.0/Shell.dll"
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}


def require(value, message):
    if not value:
        raise RuntimeError(message)


def run(args, **kwargs):
    return subprocess.run(["dotnet", *args], cwd=HERE, timeout=120, **kwargs)


def check_exhaustiveness():
    # Same Shell, one omitted case. Fail only for the expected compiler diagnostic.
    with TemporaryDirectory(dir=HERE) as temp:
        folder = Path(temp)
        for name in (
            "Shell.csproj",
            "packages.lock.json",
            "EvidenceReader.cs",
            "Program.cs",
        ):
            shutil.copy(HERE / "Shell" / name, folder / name)
        program = folder / "Program.cs"
        lines = program.read_text().splitlines()
        remaining = [s for s in lines if not s.strip().startswith("CheckFailed f =>")]
        require(len(remaining) == len(lines) - 1, "Cannot locate union arm")
        program.write_text("\n".join(remaining) + "\n")
        run(["restore", folder, "--locked-mode"], check=True)
        probe = run(
            ["build", folder, "-c", "Release", "--no-restore", "-m:1"],
            capture_output=True,
            text=True,
        )
        errors = [line for line in probe.stdout.splitlines() if ": error " in line]
        require(
            probe.returncode != 0
            and errors
            and all("Program.cs(" in s and "error CS8509:" in s for s in errors),
            probe.stdout + probe.stderr,
        )
        print("Omitting CheckFailed failed compilation with CS8509")
        return "CS8509"


def cli(profile, spec, data, status, reason=None):
    payload = data if isinstance(data, bytes) else json.dumps(data).encode()
    proc = run([DLL, profile, spec], input=payload, capture_output=True)
    require(
        proc.returncode == CODES[status] and not proc.stderr,
        (spec, status, proc.stdout, proc.stderr),
    )
    output = json.loads(proc.stdout)
    require(output["status"] == status and output["exit"] == proc.returncode, output)
    if status != "pass":
        require(output["source"] and output["reason"], output)
    if reason:
        require(output["reason"] == reason, (reason, output))
    return output


def gate_oracle():
    baseline = ROOT / "research/core/poc-core01"
    suite = runpy.run_path(str(baseline / "suite.py"))
    items = list(suite["cases"]())
    payload, expected = suite["batch"](items)
    previous = json.loads((baseline / "results/correctness.json").read_text())
    require(
        sha256(payload).hexdigest() == previous["inputSha256"], "CORE01 input changed"
    )
    require(
        sha256(expected).hexdigest() == previous["expectedSha256"],
        "CORE01 expectations changed",
    )
    for _ in range(2):
        result = run(
            [DLL, "gate", GATE, "--batch"],
            input=payload,
            capture_output=True,
            check=True,
        )
        require(result.stdout == expected and not result.stderr, "Gate batch mismatch")
    exits = {}
    for status in CODES:
        rows = suite["rows"]([status] + ["pass"] * 6)
        exits[status] = cli("gate", GATE, rows, status)["exit"]
    return dict(
        total=len(items),
        groups=previous["groups"],
        outputSha256=sha256(result.stdout).hexdigest(),
        mismatches=0,
        exits=exits,
    )


def replay(directory):
    documents = json.loads((FCIS / "results/evidence.json").read_text())["cases"]
    recipes = yaml.safe_load((FCIS / "cases.yaml").read_text())
    require(
        set(documents) == set(recipes) and len(documents) == 32, "POC-04 fixture drift"
    )

    def policy(name):
        recipe = recipes[name]
        spec = (
            policy(recipe["sameAs"])
            if "sameAs" in recipe
            else yaml.safe_load((FCIS / "architecture.yaml").read_text())
        )
        for path, value in recipe.get("set", {}).items():
            parent = spec
            *parts, key = path.split(".")
            for part in parts:
                parent = parent[part]
            parent[key] = value
        return spec

    decisions = {}
    for name, report in documents.items():
        file = directory / (name + ".yaml")
        change = recipes[name].get("change")
        text = yaml.safe_dump(policy(name))
        if change == "duplicate":
            text += "version: 1\n"
        if change != "remove-policy":
            file.write_text(text)
        data = {k: report[k] for k in ("projectReferences", "observedUses")}
        data["diagnostics"] = [
            {k: item[k] for k in ("id", "severity")} for item in report["diagnostics"]
        ]
        status = recipes[name]["expect"][0]
        require(report["status"] == status, name)
        decisions[name] = cli("fcis", file, data, status)
    return decisions


def probes(directory):
    spec = FCIS / "architecture.yaml"

    def clean():
        graph = {"Core": [], "Infrastructure": [], "Shell": ["Core", "Infrastructure"]}
        return dict(projectReferences=graph, observedUses=graph.copy(), diagnostics=[])

    results = {}

    def probe(name, data, status, reason=None):
        results[name] = cli("fcis", spec, data, status, reason)

    for name, field, layer, values, status, reason in [
        (
            "permitted-unused",
            "projectReferences",
            "Infrastructure",
            ["Core"],
            "pass",
            None,
        ),
        (
            "forbidden-unused",
            "projectReferences",
            "Core",
            ["Infrastructure"],
            "block",
            "AR004",
        ),
        ("forbidden-use", "observedUses", "Core", ["Infrastructure"], "block", "AR001"),
        (
            "unexpected-use",
            "observedUses",
            "Infrastructure",
            ["Core"],
            "block",
            "AR005",
        ),
        ("missing-use", "observedUses", "Shell", ["Core"], "block", "AR005"),
        ("cycle", "projectReferences", "Core", ["Shell"], "block", "AR002"),
        (
            "invalid-layer",
            "observedUses",
            "Core",
            ["Alien"],
            "check-failed",
            "invalid-shape",
        ),
        (
            "duplicate-edge",
            "projectReferences",
            "Shell",
            ["Core", "Core"],
            "check-failed",
            "invalid-shape",
        ),
    ]:
        data = clean()
        data[field][layer] = values
        probe(name, data, status, reason)
    for name, findings, status, reason in [
        ("review-block", [("FC012U", "warning"), ("FC012", "error")], "block", "FC012"),
        (
            "block-failure",
            [("FC012", "error"), ("AR006", "error")],
            "check-failed",
            "AR006",
        ),
        (
            "failure-block",
            [("DU000", "error"), ("FC012", "error")],
            "check-failed",
            "DU000",
        ),
        ("analyzer-failed", [("AD0001", "warning")], "check-failed", "AD0001"),
        ("compiler-failed", [("CS0103", "error")], "check-failed", "CS0103"),
        ("unknown-severity", [("FC012", "quiet")], "check-failed", "invalid-finding"),
    ]:
        data = clean()
        data["diagnostics"] = [dict(id=k, severity=v) for k, v in findings]
        probe(name, data, status, reason)
    data = clean()
    del data["observedUses"]["Shell"]
    probe("incomplete", data, "check-failed", "missing-observation")
    data["diagnostics"] = [dict(id="FC012U", severity="warning")]
    probe("incomplete-review", data, "check-failed", "missing-observation")
    probe("no-inventory", {"diagnostics": []}, "check-failed", "invalid-shape")
    probe(
        "duplicate-field",
        b'{"diagnostics":[],"diagnostics":[],"projectReferences":{},"observedUses":{}}',
        "check-failed",
        "invalid-shape",
    )
    probe("bad-json", b"{", "check-failed", "invalid-json")
    probe("empty-input", b"", "check-failed", "invalid-json")
    # Well-formed JSON whose text cannot be decoded.
    data = clean()
    data["diagnostics"] = [dict(id="X", severity="error")]
    raw = json.dumps(data).encode()
    for name, before, after in [
        ("invalid-utf8", b'"X"', b'"\xff"'),
        ("lone-surrogate-field", b'"observedUses"', b'"\\ud800"'),
    ]:
        require(raw.count(before) == 1, name)
        probe(name, raw.replace(before, after), "check-failed", "invalid-shape")
    results["lone-surrogate-slot"] = cli(
        "gate", GATE, [["\ud800", "pass", 0]], "check-failed", "invalid-shape"
    )
    results["bad-gate-spec"] = cli("gate", spec, [], "check-failed", "SPEC003")
    # Same complete inventory, one changed declaration, no supplied analyzer findings.
    changed = directory / "intent.yaml"
    doc = yaml.safe_load(spec.read_text())
    doc["expectedUses"]["Shell"] = ["Core"]
    changed.write_text(yaml.safe_dump(doc))
    results["changed-intent"] = cli("fcis", changed, clean(), "block", "AR005")
    return results


if __name__ == "__main__":
    run(["restore", "Shell", "--locked-mode"], check=True)
    run(["build", "Shell", "--no-restore", "-m:1", "-c", "Release"], check=True)
    run(["run", "--project", "Tests", "-c", "Release"], check=True)
    compiler = check_exhaustiveness()
    gate = gate_oracle()
    with TemporaryDirectory() as temp:
        history = replay(Path(temp))
        additional = probes(Path(temp))
    print(
        "Gate",
        gate["total"],
        "FCIS",
        len(history),
        Counter(r["status"] for r in history.values()),
        "extra",
        len(additional),
    )
    snapshot = dict(
        gate=gate,
        fcis=history,
        additional=additional,
        graphs=dict(total=512, cyclic=487),
        missingUnionArm=compiler,
    )
    file = HERE / "results/evidence.json"
    if sys.argv[1:] == ["--record"]:
        file.write_text(json.dumps(snapshot, sort_keys=True, indent=2) + "\n")
    else:
        require(
            snapshot == json.loads(file.read_text()),
            "Evidence changed, inspect before recording",
        )
