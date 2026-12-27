"""Executable FCIS gate. Use only on trusted SDK projects. No fixture logic is executed here."""

import argparse
import graphlib
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path
from urllib.parse import quote, unquote, urlparse
from xml.etree import ElementTree as ET
import yaml
from spec import ROOT, ROLES, parse, project, encode

SDK = "11.0.101"
STATUS = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
BASE = {"AR001", "AR003", "AR005", "AR006", "CH0001", "IM001"} | {
    f"DU00{i}" for i in range(6)
}
PURITY = {"FC012", "FC012U"}
TARGETS = ROOT / "Engine/Gate.targets"
ENV = dict(
    os.environ,
    DOTNET_NOLOGO="1",
    DOTNET_CLI_TELEMETRY_OPTOUT="1",
    DOTNET_CLI_UI_LANGUAGE="en-US",
    DOTNET_CLI_USE_MSBUILD_SERVER="0",
    MSBUILDUSESERVER="0",
    DOTNET_PROCESSOR_COUNT="2",
)


def dotnet(*args, allow_failure=False):
    r = subprocess.run(
        ["dotnet", *args],
        cwd=ROOT,
        text=True,
        env=ENV,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        timeout=180,
    )
    if r.returncode and not allow_failure:
        raise RuntimeError(r.stdout[-1400:])
    return r


def prepare():
    if dotnet("--version").stdout.strip() != SDK:
        raise RuntimeError(f"Expected SDK {SDK}")
    dotnet("build", "Engine", "-c", "Release", "-m:1")


def discover(root):
    return {
        p.relative_to(root).as_posix(): p
        for p in sorted(root.rglob("*.csproj"))
        if not {"obj", "bin", ".git", ".work"}.intersection(p.relative_to(root).parts)
    }


def diagnostic(code, message, layer="", file="", line=0, column=0, severity="error"):
    return dict(
        id=code,
        layer=layer,
        file=file,
        line=line,
        column=column,
        severity=severity,
        message=message,
    )


def inventory(root, p, projects, props, report):
    issues = report["diagnostics"]
    configured = {v["project"]: k for k, v in p["layers"].items()}
    for path in sorted(set(projects) ^ set(configured)):
        issues.append(
            diagnostic(
                "AR003",
                "Missing project" if path in configured else "Unmapped project",
                configured.get(path, ""),
                path,
            )
        )
    if issues:
        return False
    paths = {path.resolve(): configured[rel] for rel, path in projects.items()}
    graph = {}
    for rel, path in projects.items():
        name = configured[rel]
        if not path.resolve().is_relative_to(root) or path.is_symlink():
            raise ValueError(f"Project outside inventory: {rel}")
        result = dotnet(
            "msbuild",
            str(path),
            "-nologo",
            *props,
            "-getProperty:AssemblyName,TargetFramework,TargetFrameworks,NoWarn",
            "-getItem:ProjectReference",
        )
        info = json.loads(result.stdout)
        values = info["Properties"]
        if values["AssemblyName"] != p["layers"][name]["assembly"]:
            issues.append(
                diagnostic(
                    "AR003", "Assembly does not match its configured layer", name, rel
                )
            )
        if values["TargetFramework"] != "net11.0" or values["TargetFrameworks"]:
            raise ValueError("Only single-target net11.0 projects are supported")
        suppressed = (BASE | PURITY) & set(
            re.split(r"[,;\s]+", values["NoWarn"].upper())
        )
        if suppressed:
            issues.append(
                diagnostic(
                    "AR006", f"Suppressed diagnostics: {sorted(suppressed)}", name, rel
                )
            )
        targets = set()
        for item in info["Items"]["ProjectReference"]:
            target = paths.get(Path(item["FullPath"]).resolve())
            if target is None:
                issues.append(
                    diagnostic(
                        "AR003",
                        "Reference outside inventory: " + item["Identity"],
                        name,
                        rel,
                    )
                )
            else:
                targets.add(target)
        graph[name] = sorted(targets)
        for dest in sorted(targets - set(p["layers"][name]["dependencies"])):
            issues.append(
                diagnostic(
                    "AR004",
                    f"{name} -> {dest} is a forbidden ProjectReference",
                    name,
                    rel,
                )
            )
    report["projectReferences"] = graph
    try:
        graphlib.TopologicalSorter(graph).prepare()
    except graphlib.CycleError as err:
        issues.append(diagnostic("AR002", "Project cycle: " + " -> ".join(err.args[1])))
    # Do not ask MSBuild to restore cycles or projects outside our inventory.
    # An acyclic forbidden reference can still be checked for actual use.
    return all(d["id"] == "AR004" for d in issues)


def read_log(path, name, digest, root, report):
    run = json.loads(path.read_text(encoding="utf-8-sig"))["runs"][0]
    required = BASE | (PURITY if name == "Core" else set())
    executed = {
        r["id"]
        for r in run["tool"]["driver"].get("rules", [])
        if "executionTimeInSeconds" in r.get("properties", {})
    }
    missing = required - executed
    issues = report["diagnostics"]

    def fail(desc):
        issues.append(diagnostic("AR006", desc, name))

    if missing:
        fail("Missing analyzer execution evidence for " + ", ".join(sorted(missing)))
    if name != "Core" and executed & PURITY:
        fail("Purity analyzer loaded outside Core")
    for invocation in run.get("invocations", []):
        for entry in invocation.get("ruleConfigurationOverrides", []):
            rule = entry["descriptor"].get("id")
            config = entry["configuration"]
            if rule in required and (
                config.get("enabled") is False or config.get("level") == "none"
            ):
                fail("Disabled diagnostic " + rule)
    receipts = []
    for row in run.get("results", []):
        code = row["ruleId"]
        msg = row["message"]["text"]
        if row.get("suppressions") or row.get("suppressionStates"):
            if code in required:
                fail("Suppressed diagnostic " + code)
            continue
        if code == "CH0001":
            receipts.append(msg)
            continue
        level = row.get("level", "warning")
        if code.startswith("AD") or code in ("CS8032", "CS8034", "CS9057"):
            fail("Analyzer error " + code)
        if code not in required and level not in ("error", "warning"):
            continue
        loc = (row.get("locations") or [{}])[0].get("physicalLocation", {})
        region = loc.get("region", {})
        uri = loc.get("artifactLocation", {}).get("uri", "")
        file = Path(unquote(urlparse(uri).path))
        relative = (
            file.relative_to(root).as_posix()
            if file.is_relative_to(root)
            else file.name
        )
        if code in required and code != "FC012U" and level != "error":
            fail(f"{code} unexpectedly downgraded")
        issues.append(
            diagnostic(
                code,
                msg,
                name,
                relative,
                region.get("startLine", 0),
                region.get("startColumn", 0),
                level,
            )
        )
    prefix = f"{digest}|{name}|"
    valid = len(receipts) == 1 and receipts[0].startswith(prefix)
    if not valid:
        fail("Expected a single matching layer and policy receipt")
    else:
        uses = receipts[0][len(prefix) :]
        report["observedUses"][name] = uses.split(",") if uses else []
    report["coverage"][name] = dict(
        policyMatched=valid, rules=sorted(executed & (BASE | PURITY))
    )


def analyze(root, p, work, report):
    props = [
        "-p:Configuration=Release",
        f"-p:CustomAfterMicrosoftCommonTargets={TARGETS}",
        f"-p:CHOutput={work}",
        f"-p:CHPureAssembly={p['layers']['Core']['assembly']}",
    ]
    projects = discover(root)
    if not inventory(root, p, projects, props, report):
        return
    sln = ET.Element("Solution")
    for file in projects.values():
        ET.SubElement(sln, "Project", Path=str(file))
    ET.ElementTree(sln).write(work / "Build.slnx", encoding="utf-8")
    r = dotnet(
        "build",
        str(work / "Build.slnx"),
        "-m:1",
        "--no-incremental",
        "-c",
        "Release",
        *props[1:],
        allow_failure=True,
    )
    (work / "build.log").write_text(r.stdout)
    report["buildExit"] = r.returncode
    issues = report["diagnostics"]
    graph = report["projectReferences"]
    blocked = set()
    for name in graphlib.TopologicalSorter(graph).static_order():
        layer = p["layers"][name]
        file = work / (layer["assembly"] + ".sarif")
        if file.is_file():
            start = len(issues)
            read_log(file, name, report["compilerPolicySha256"], root, report)
            if any(d["severity"] == "error" for d in issues[start:]):
                blocked.add(name)
        elif r.returncode and blocked.intersection(graph[name]):
            report["skipped"].append(name)
            blocked.add(name)
        else:
            issues.append(diagnostic("AR006", "No compiler report", name))
    if r.returncode and (
        not blocked or re.search(r"\berror (?:MSB|NU|NETSDK)\d+", r.stdout)
    ):
        issues.append(diagnostic("AR006", "Unclassified build failure (see build.log)"))


def sarif(report):
    """Summarize both MSBuild preflight and compiler diagnostics with inventory-relative locations."""
    results = []
    for row in report["diagnostics"]:
        item = dict(
            ruleId=row["id"],
            message=dict(text=row["message"]),
            level=row["severity"],
            properties=dict(layer=row["layer"]),
        )
        if row["file"]:
            loc = dict(artifactLocation=dict(uri=quote(row["file"])))
            if row["line"]:
                loc["region"] = dict(
                    startLine=row["line"], startColumn=max(1, row["column"])
                )
            item["locations"] = [dict(physicalLocation=loc)]
        results.append(item)
    return dict(
        version="2.1.0",
        runs=[
            dict(
                tool=dict(driver=dict(name="CH.Architecture POC-04")),
                results=results,
                properties=dict(decision=report["status"]),
                invocations=[
                    dict(
                        executionSuccessful=report["status"] != "check-failed",
                        exitCode=STATUS[report["status"]],
                    )
                ],
            )
        ],
    )


def evaluate(root, policy, work):
    # An empty directory per invocation prevents stale SARIF from satisfying AR006.
    root = root.resolve()
    work = work.resolve()
    work.mkdir(parents=True, exist_ok=False)
    report = dict(
        sdk=SDK,
        projectReferences={},
        observedUses={},
        coverage={},
        skipped=[],
        diagnostics=[],
        buildExit=None,
    )
    unresolved = "review"
    try:
        if not policy.is_file():
            raise ValueError("Architecture policy is missing")
        if not root.is_dir():
            raise ValueError("Project inventory root is missing")
        text = policy.read_text()
        report["specSha256"] = hashlib.sha256(text.encode()).hexdigest()
        parsed = parse(text)
        p = parsed[0]
        report["compilerPolicySha256"] = project(parsed, work)
        report["allowed"] = {k: p["layers"][k]["dependencies"] for k in ROLES}
        report["expectedUses"] = p["expectedUses"]
        unresolved = p["enforcement"]["unresolved"]
        analyze(root, p, work, report)
    except (
        ValueError,
        TypeError,
        KeyError,
        IndexError,
        AttributeError,
        OSError,
        RuntimeError,
        yaml.YAMLError,
        subprocess.SubprocessError,
    ) as e:
        report["diagnostics"].append(diagnostic("AR006", str(e)[:700]))
    rows = report["diagnostics"]
    rows.sort(
        key=lambda d: (
            d["id"],
            d["layer"],
            d["file"],
            d["line"],
            d["column"],
            d["message"],
        )
    )
    if any(
        d["id"] in ("AR006", "DU000")
        or d["id"].startswith("AD")
        or (d["id"].startswith("CS") and d["severity"] == "error")
        for d in rows
    ):
        status = "check-failed"
    elif any(d["severity"] == "error" for d in rows) or (
        rows and unresolved == "block"
    ):
        status = "block"
    elif rows:
        status = "review"
    else:
        status = "pass"
    report["status"] = status
    (work / "report.json").write_text(encode(report))
    (work / "report.sarif").write_text(encode(sarif(report)))
    return report


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", type=Path, default=ROOT / "Demo")
    ap.add_argument("--policy", type=Path, default=ROOT / "architecture.yaml")
    ap.add_argument("--out", type=Path, default=ROOT / ".work")
    ap.add_argument(
        "--json", action="store_true", help="Emit the full report to stdout"
    )
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    try:
        prepare()
    except (OSError, RuntimeError, subprocess.SubprocessError) as err:
        if args.json:
            print(
                encode(
                    dict(
                        status="check-failed",
                        diagnostics=[diagnostic("AR006", str(err))],
                    )
                )
            )
        else:
            print("AR006", err, file=sys.stderr)
        return STATUS["check-failed"]
    folder = Path(tempfile.mkdtemp(dir=args.out, prefix="scan-")) / "artifacts"
    result = evaluate(args.root, args.policy, folder)
    if args.json:
        print(encode(result), end="")
        return STATUS[result["status"]]
    for d in result["diagnostics"]:
        print(f"{d['id']} {d['layer']} {d['file']}:{d['line']} {d['message']}")
    print(result["status"].upper(), folder / "report.json")
    return STATUS[result["status"]]


if __name__ == "__main__":
    sys.exit(main())
