"""Run from poc-03, using the pinned SDK. Only the positive demo executes."""

from pathlib import Path
from collections import Counter
import json
import os
import subprocess
import hashlib
import sys
import shutil
import yaml
from policy import parse, UniqueLoader

ROOT = Path(__file__).resolve().parent
os.chdir(ROOT)
os.environ.update(
    DOTNET_NOLOGO="1",
    DOTNET_CLI_TELEMETRY_OPTOUT="1",
    DOTNET_CLI_UI_LANGUAGE="en-US",
    DOTNET_CLI_USE_MSBUILD_SERVER="0",
    MSBUILDUSESERVER="0",
    PythonExe=sys.executable,
)
WORK = ROOT / ".work"
OUT = ROOT / "results"
WORK.mkdir(exist_ok=True)
OUT.mkdir(exist_ok=True)
POLICY = Path("architecture.yaml").read_text()
CASES = yaml.load(Path("cases.yaml").read_text(), Loader=UniqueLoader)


def inputs():
    built = {}
    for c in CASES:
        key = c["id"]
        if key in built:
            raise ValueError("duplicate case " + key)
        if "sameAs" in c:
            obj = yaml.safe_load(POLICY)
            [(path, value)] = c["set"].items()
            group, _, flag = path.rpartition(".")
            (obj[group] if group else obj)[flag] = value
            prev = built[c["sameAs"]]
            policy = parse(yaml.safe_dump(obj))
            if sum(v != prev["Policy"][k] for k, v in policy.items()) != 1:
                raise ValueError("expected one policy change")
            built[key] = dict(prev, Id=key, Policy=policy)
            continue
        member = c.get("member", "")
        method = c.get(
            "method", "public static OrderEffect Decide(int id) => new Save(id);"
        )
        core = f"""{c.get('preamble','')}
namespace Shop.Storage.Sql {{ public sealed record Row(int Id); }}
namespace Shop.StorageLite {{ public sealed record Row(int Id); }}
namespace Shop.Core {{
    public sealed record Save(int Id) {{ {member} }}
    public sealed record Reject(string Reason);
    public sealed record Review(int Id);
    public union OrderEffect(Save, Reject, Review);
    {c.get('extra','')}
    public static class Orders {{ {method} }}
}}
"""
        arms = c.get("arms", "Save s => s.Id, Reject => 0, Review => -1")
        dispatch = f"public static int Route(OrderEffect d) => d switch {{ {arms} }};"
        if "statement" in c:
            dispatch = (
                "public static int Route(OrderEffect d) { switch (d) { "
                + c["statement"]
                + " } }"
            )
            if "default:" not in dispatch:
                dispatch = dispatch[:-1] + " return -1; }"
        if c.get("other"):
            dispatch = "public static int Route(int n) => n switch { 1 => 1, _ => -1 };"
        shell = f"""using Shop.Core;
namespace Shop.Shell;
public static class Dispatcher {{
    {dispatch}
    {c.get('shell','')}
}}
"""
        built[key] = dict(
            Id=key,
            Core=core,
            Shell=shell,
            Storage=c.get("storage", False),
            Policy=parse(POLICY),
        )
    return built


def dotnet(*args, cwd=ROOT, failure=False):
    r = subprocess.run(
        ["dotnet", *args],
        cwd=cwd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        timeout=150,
    )
    if (r.returncode != 0) != failure:
        raise RuntimeError(r.stdout[-2600:])
    return r.stdout.strip()


def suite():
    built = inputs()
    (WORK / "inputs.json").write_text(json.dumps(list(built.values()), indent=2))
    dotnet("build", "Suite", "-c", "Release", "-m:1")
    dotnet(
        "Suite/bin/Release/net11.0/Suite.dll", ".work/inputs.json", ".work/actual.json"
    )
    return built, json.loads((WORK / "actual.json").read_text())


def build_checks():
    # Never run a negative fixture. Each modified source lives under .work.
    import re

    dotnet("build", "Demo/Shell", "-c", "Release", "-m:1")
    demo = dotnet("Demo/Shell/bin/Release/net11.0/Shop.Shell.dll")
    if demo != "orders=5 attempts=10 writes=5":
        raise RuntimeError(demo)
    test = WORK / "integration"
    if test.exists():
        shutil.rmtree(test)
    test.mkdir()
    for folder in ["Demo", "Analyzer", "Purity"]:
        shutil.copytree(
            folder, test / folder, ignore=shutil.ignore_patterns("obj", "bin")
        )
    for name in [
        "Directory.Build.props",
        "global.json",
        "policy.py",
        "architecture.yaml",
    ]:
        shutil.copy2(name, test)
    results = {}

    def reject(project, path, changes, expected, scenario):
        file = test / path
        text = (ROOT / path).read_text()
        for before, after in changes:
            if text.count(before) != 1:
                raise ValueError(before)
            text = text.replace(before, after)
        file.write_text(text)
        log = dotnet("build", project, "-c", "Release", "-m:1", cwd=test, failure=True)
        (WORK / (scenario + ".log")).write_text(log)
        errors = sorted(set(re.findall(r"\berror ([A-Z]+[0-9]+[A-Z]*):", log)))
        if errors != sorted(expected) or "AD0001" in log:
            raise RuntimeError(log[-2200:])
        results[project + " (" + scenario + ")"] = errors

    reject(
        "Demo/Shell",
        "Demo/Shell/Program.cs",
        [('RequestReview q => Send(q.Id, "review")', "")],
        ["CS8509", "DU001"],
        "missing-arm",
    )
    reject(
        "Demo/Shell",
        "Demo/Shell/Program.cs",
        [('RequestReview q => Send(q.Id, "review")', '_ => "unknown"')],
        ["DU001", "DU002"],
        "discard",
    )
    reject(
        "Demo/Core",
        "Demo/Core/Orders.cs",
        [
            (
                "public sealed record RequestReview(int Id);",
                """public sealed record RequestReview(int Id)
{
    public int[] Values { get; init; } = [];
    public Action? Callback { get; init; }
}
public union Leak(System.IO.FileInfo, RejectOrder);""",
            ),
            ("if (order.AmountInCents <= 0)", "if (System.DateTime.UtcNow.Year <= 0)"),
        ],
        ["DU003", "DU004", "DU005", "FC012"],
        "invalid-effect",
    )
    return dict(positive=demo, negative=results)


def validate_schema():
    invalid = [
        POLICY.replace("version: 1", "version: 2"),
        POLICY + "version: 1\n",
        POLICY.replace("allowMutableState", "allowMutableStates"),
        POLICY.replace("allowMutableState: false", 'allowMutableState: "false"'),
        POLICY.replace("execution: shell", "execution: core"),
    ]
    for source in invalid:
        try:
            parse(source)
        except ValueError:
            continue
        raise ValueError("Malformed policy accepted")
    return len(invalid)


def report(built, observed, checks):
    if list(built) != list(observed):
        raise RuntimeError("missing or reordered observations")
    evidence = {}
    failures = []
    rows = []
    counts = Counter()
    for c in CASES:
        key = c["id"]
        diags = observed[key]
        actual = sorted({d["id"] for d in diags})
        expected = sorted(c["expect"])
        if actual != expected:
            failures.append(f"{key} expected {expected} got {actual}")
        for d in diags:
            level = (
                "Warning"
                if d["id"].startswith("CS") or d["id"] == "FC012U"
                else "Error"
            )
            if d["severity"] != level:
                failures.append(f"{key} wrong severity for {d['id']}")
        decision = (
            "block"
            if any(d["severity"] == "Error" for d in diags)
            else "review" if diags else "pass"
        )
        contents = built[key]
        payload = [contents[f] for f in ["Core", "Shell", "Storage"]]
        digest = hashlib.sha256(json.dumps(payload).encode()).hexdigest()
        if "sameAs" in c and digest != evidence[c["sameAs"]]["inputSha256"]:
            raise ValueError("paired test changed source")
        evidence[key] = dict(
            inputSha256=digest,
            expected=expected,
            actual=actual,
            decision=decision,
            diagnostics=diags,
        )
        group = "policy" if "sameAs" in c else "baseline"
        counts[group, decision] += 1

        def select(prefix):
            return ", ".join(a for a in actual if a.startswith(prefix)) or "—"

        rows.append(
            "| "
            + " | ".join([key, select("CS"), select("DU"), select("FC"), decision])
            + " |"
        )
    if failures:
        raise RuntimeError("\n".join(failures))
    summary = [
        "# POC-03 results",
        "",
        f"All {len(evidence)} cases matched their expected diagnostic IDs and severities.",
        "",
        "[Protocol](../README.md) · [Test inputs](../cases.yaml) · [Diagnostics](evidence.json)",
        "",
        "| Policy | Pass | Review | Block |",
        "|---|---:|---:|---:|",
    ]
    for kind in ["baseline", "policy"]:
        title = "Default policy" if kind == "baseline" else "One policy change"
        summary.append(
            "| "
            + title
            + " | "
            + " | ".join(str(counts[kind, v]) for v in ["pass", "review", "block"])
            + " |"
        )
    summary += [
        "",
        "Compiler warnings are shown at native severity. The demo promotes warnings to errors. A blocked negative fixture is an expected test outcome.",
        "",
        "| Case | C# 15 | CH unions | Core purity | Decision |",
        "|---|---|---|---|---|",
        *rows,
        "",
        "## Build checks",
        "",
        f"- Clean demo passed with `{checks['positive']}`.",
        *[
            f"- Modified {k} failed with {', '.join(v)}."
            for k, v in checks["negative"].items()
        ],
        f"- Rejected {checks['invalidPolicies']} invalid policy inputs before analysis.",
        "",
    ]
    return {
        "outcomes.md": "\n".join(summary),
        "evidence.json": json.dumps(
            dict(sdk="11.0.101", checks=checks, cases=evidence), indent=2
        )
        + "\n",
    }


if __name__ == "__main__":
    if sys.argv[1:] not in ([], ["--check"]):
        raise SystemExit("Usage: python3 run.py [--check]")
    if dotnet("--version") != "11.0.101":
        raise RuntimeError("Install SDK 11.0.101")
    invalid = validate_schema()
    built, observed = suite()
    checks = build_checks()
    checks["invalidPolicies"] = invalid
    outputs = report(built, observed, checks)
    for file, value in outputs.items():
        path = OUT / file
        if "--check" in sys.argv:
            if path.read_text() != value:
                raise RuntimeError(f"Result drift in {path}")
        else:
            path.write_text(value)
    print(outputs["outcomes.md"].splitlines()[2])
    print(json.dumps(checks))
