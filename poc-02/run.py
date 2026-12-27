"""Run four real engines. Only generated .runs subdirectories contain test projects."""

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
from concurrent.futures import ThreadPoolExecutor

import yaml

from build_cases import ROOT, compile_policy, fixture, dump, y, load

os.chdir(ROOT)
os.environ.update(
    DOTNET_CLI_TELEMETRY_OPTOUT="1",
    DOTNET_CLI_UI_LANGUAGE="en-US",
    DOTNET_NOLOGO="1",
    DOTNET_PROCESSOR_COUNT="2",
    NO_COLOR="1",
)
CALM = ROOT / "node_modules/.bin/calm"
LINT = ROOT / ".tools/arch-linter-net"
UNIT = ROOT / "archunit/bin/Release/net10.0/Bench.dll"
TOOLS = ["CALM", "Guardian", "ArchLinterNet", "ArchUnitNET"]
OUT = ROOT / "results"


def invoke(d, tag, cmd, accepted=(0, 1)):
    r = subprocess.run(cmd, cwd=d, capture_output=True, text=True, timeout=180)
    (d / (tag + ".out")).write_text(r.stdout)
    (d / (tag + ".err")).write_text(r.stderr)
    if r.returncode not in accepted:
        raise RuntimeError(
            f"{d.name} {tag} failed (exit {r.returncode}): {(r.stdout+r.stderr)[:650]}"
        )
    return r.returncode, r.stdout


def diag(status, rc, evidence, **details):
    return dict(status=status, exit=rc, evidence=evidence, **details)


def check_calm(d):
    rc, o = invoke(
        d,
        "calm",
        [
            CALM,
            "validate",
            "-p",
            "pattern.json",
            "-a",
            "architecture.json",
            "-f",
            "json",
        ],
    )
    r = json.loads(o)
    rows = r["jsonSchemaValidationOutputs"] + r["spectralSchemaValidationOutputs"]
    if any(
        x.get("source") != "architecture" and x["severity"] == "error" for x in rows
    ):
        raise RuntimeError(f"Invalid pattern in {d.name}")
    if bool(rc) != r["hasErrors"]:
        raise ValueError("CALM status mismatch")
    return diag(
        "reject" if rc else "pass",
        rc,
        [{k: v[k] for k in ("severity", "code", "path", "message")} for v in rows],
    )


def check_guardian(d):
    cmd = ["dotnet", "build", "Shop.slnx", "-c", "Release", "-m:1", "-v:minimal"]
    if os.getenv("POC_FEED"):
        cmd += ["--source", os.environ["POC_FEED"]]
    rc, o = invoke(d, "guardian", cmd)
    if re.search("AD000[12]|CS803[24]|CS9057|: error (?!AG000)", o):
        raise RuntimeError(o[-1800:])
    lines = sorted(
        set(
            l.split(" [")[0].replace(str(d) + "/", "")
            for l in o.splitlines()
            if re.search(r"(error|warning) AG\d+", l)
        )
    )
    if "AG000" in o:
        if d.name != "unmapped" or "Orphan" not in o:
            raise RuntimeError(o[-1800:])
        if rc:
            # Build the same C# without analyzers so PE consumers can inspect it.
            invoke(d, "emit", cmd + ["--no-restore", "-p:RunAnalyzers=false"], (0,))
        return diag("unmapped", rc, lines)
    if rc or any("AG002" not in l for l in lines):
        raise RuntimeError(o[-1800:])
    for project in (d / "src").glob("Shop.*"):
        f = project / "obj/project.assets.json"
        if (
            "ArchitectureGuardian.Analyzers/0.6.0"
            not in json.loads(f.read_text())["libraries"]
        ):
            raise RuntimeError(f)
    return diag("reject" if lines else "pass", rc, lines)


def check_lint(d, namespace_only=False):
    name = "linter.yml"
    if namespace_only:
        name = "namespace-only.yml"
        conf = yaml.safe_load((d / "linter.yml").read_text())
        del conf["contracts"]["strict_assembly_dependency"]
        (d / name).write_text(y(conf))
    rc, o = invoke(
        d,
        "namespace" if namespace_only else "linter",
        [LINT, "--policy", name, "--mode", "strict", "--format", "json"],
    )
    r = json.loads(o)
    if r["preflight_diagnostics"] or bool(rc) == r["passed"]:
        raise RuntimeError(o[:700])
    rows = r["violations"] + r["coverage_findings"]
    if bool(rc) != bool(rows):
        raise RuntimeError("Unclassified ArchLinterNet result " + o[:500])
    return diag(
        "reject" if rc else "pass",
        rc,
        [row["details"] for row in rows],
        coverage=r["coverage_summary"][0]["counts"],
    )


def check_unit(d, dlls):
    rc, o = invoke(d, "archunit", ["dotnet", UNIT, "archunit.json", *dlls])
    r = json.loads(o)
    if bool(rc) != bool(r["problems"]) or not all(r["counts"].values()):
        raise RuntimeError(o)
    return diag("reject" if rc else "pass", rc, r["problems"], counts=r["counts"])


def run(pair):
    key, c = pair
    if not re.fullmatch("[A-Za-z0-9-]+", key):
        raise ValueError(key)
    d = ROOT / ".runs" / key
    if d.exists():
        shutil.rmtree(d)
    spec = load("architecture.yaml")
    if key == "flip":
        spec["layers"]["Shell"].remove("Storage")
        (ROOT / "results/flip.yaml").write_text(y(spec))
    fixture(d, c, compile_policy(spec))
    model = check_calm(d)
    guardian = check_guardian(d)
    dlls = []
    (d / "artifacts").mkdir()
    for proj in sorted((d / "src").glob("Shop.*")):
        src = proj / "bin/Release/net10.0" / (proj.name + ".dll")
        dlls.append(shutil.copy(src, d / "artifacts"))
    lint = check_lint(d)
    unit = check_unit(d, dlls)
    result = dict(zip(TOOLS, [model, guardian, lint, unit]))
    result["namespaceOnly"] = check_lint(d, True)
    result["input"] = hashlib.sha256(
        b"".join(
            f.read_bytes()
            for f in sorted((d / "src").glob("*/*.cs"))
            + sorted((d / "src").glob("*/*.csproj"))
            + [d / "architecture.json"]
        )
    ).hexdigest()
    print(key, *(result[t]["status"] for t in TOOLS), flush=True)
    (d / "outcomes.json").write_text(dump(result))
    return key, result


def summarize(cases, records):
    out = [
        "# Observed outcomes",
        "",
        "Each row uses one fixture. CALM checks its declared model. Guardian uses the compiler analyzer. ArchLinterNet and ArchUnitNET check its assemblies.",
        "",
        "A pass means no blocking finding under this policy. Guardian unmapped means AG000 stopped the build. NS is an extra ArchLinterNet run with the assembly contract removed.",
        "",
        "[Method and interpretation](../README.md) · [Oracle](../cases.yaml) · [Evidence](evidence.json)",
        "",
        "| Case | Group | CALM | Guardian | ArchLinterNet | ArchUnitNET | NS |",
        "|---|---|---|---|---|---|---|",
    ]
    mismatches = []
    scored = 0
    probes = 0
    for key, c in cases.items():
        r = records[key]
        obs = [r[t]["status"] for t in TOOLS + ["namespaceOnly"]]
        out.append("| " + " | ".join([key, c["group"], *obs]) + " |")
        for t, expect, got in zip(TOOLS, [c["expect"][0]] + 3 * [c["expect"][1]], obs):
            if expect == "probe":
                probes += 1
                continue
            if expect not in {"pass", "reject"}:
                raise ValueError(f"Invalid oracle in {key}")
            scored += 1
            if got != expect:
                mismatches.append(f"{key}: {t} expected {expect}, got {got}")
    out += [
        "",
        f"{scored - len(mismatches)}/{scored} expected decisions matched. {probes} code observations in scope and effect are exploratory. The extra NS runs are outside the score.",
    ]
    if mismatches:
        out += ["", "## Unexpected results", ""] + ["- " + m for m in mismatches]
    if records["flip"]["input"] != records["allow-SD"]["input"]:
        raise ValueError("Flip changed fixture")
    (OUT / "outcomes.md").write_text("\n".join(out) + "\n")
    (OUT / "evidence.json").write_text(dump(records))
    if mismatches:
        raise SystemExit("\n".join(mismatches))
    print(
        "All scored observations match the oracles. Probe outcomes are descriptive only."
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--jobs", type=int, default=2, choices=range(1, 5))
    args = parser.parse_args()
    for cmd, token in [
        (["dotnet", "--version"], "10.0.100"),
        ([CALM, "--version"], "1.77.2"),
        ([LINT, "--version"], "0.10.1"),
    ]:
        if subprocess.check_output(cmd, text=True).strip().split()[-1] != token:
            raise RuntimeError(f"Expected {token}")
    if not UNIT.exists():
        raise SystemExit("Run bootstrap.sh first.")
    OUT.mkdir(exist_ok=True)
    for name in ["evidence.json", "outcomes.md"]:
        (OUT / name).unlink(missing_ok=True)
    cases = load("cases.yaml")
    (OUT / "policies").mkdir(exist_ok=True)
    for k, v in compile_policy(load("architecture.yaml")).items():
        (OUT / "policies" / k).write_text(v)
    with ThreadPoolExecutor(max_workers=args.jobs) as pool:
        records = dict(pool.map(run, cases.items()))
    summarize(cases, records)
