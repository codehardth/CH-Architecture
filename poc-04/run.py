"""Generate isolated mutations. Only the unmodified in-memory demo executes."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tempfile
from concurrent.futures import ThreadPoolExecutor
import yaml
import gate
from spec import ROOT, UniqueLoader, encode, parse

CASES = yaml.load((ROOT / "cases.yaml").read_text(), Loader=UniqueLoader)
BASE = (ROOT / "architecture.yaml").read_text()
OUT = ROOT / "results"


def replace(path, old, new):
    text = path.read_text()
    if text.count(old) != 1:
        raise ValueError((path.name, old))
    path.write_text(text.replace(old, new))


def mutate(name, folder):
    case = CASES[name]
    if "sameAs" in case:
        policy = mutate(case["sameAs"], folder)
    else:
        policy = yaml.load(BASE, Loader=UniqueLoader)
    for path, value in case.get("set", {}).items():
        keys = path.split(".")
        obj = policy
        for k in keys[:-1]:
            obj = obj[k]
        obj[keys[-1]] = value
    if "reference" in case:
        src, dst = case["reference"].split(">")
        replace(
            folder / src / (src + ".csproj"),
            "</Project>",
            f'<ItemGroup><ProjectReference Include="../{dst}/{dst}.csproj" /></ItemGroup></Project>',
        )
    project = folder / "Core/Core.csproj"
    core = folder / "Core/Orders.cs"
    if "append" in case:
        core.write_text(core.read_text() + case["append"] + "\n")

    def inject(xml):
        replace(project, "</Project>", xml + "</Project>")

    match case.get("change"):
        case "transitive":
            replace(
                folder / "Shell/Shell.csproj",
                '<ProjectReference Include="../Core/Core.csproj" />',
                "",
            )
        case "remove-target":
            inject("""<Target Name="DropLayer" BeforeTargets="CoreCompile"><ItemGroup>
                <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'CH.Layers'" />
                </ItemGroup></Target>""")
        case "orphan":
            other = folder / "Orphan"
            other.mkdir()
            (other / "Orphan.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"/>')
        case "rename":
            replace(project, "Shop.Core", "Shop.Legacy")
        case "namespace":
            extra = folder / "Infrastructure/Other.cs"
            extra.write_text(
                "namespace Shop.InfrastructureLite; public sealed class Other {}"
            )
        case "inactive":
            inject(
                """<ItemGroup Condition="'$(Configuration)' == 'Debug'">
                <ProjectReference Include="../Infrastructure/Infrastructure.csproj" /></ItemGroup>"""
            )
        case "nowarn":
            inject("<PropertyGroup><NoWarn>$(NoWarn);FC012</NoWarn></PropertyGroup>")
        case "disabled":
            inject("<PropertyGroup><RunAnalyzers>false</RunAnalyzers></PropertyGroup>")
        case "drop-purity":
            inject("""<Target Name="Drop" BeforeTargets="CoreCompile"><ItemGroup>
                <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'Purity'" />
                </ItemGroup></Target>""")
        case "swap":
            contract = parse(BASE)[2]
            contract["NoFallback"] = False
            (folder / "Core/architecture.json").write_text(encode(contract))
            inject("""<Target Name="Swap" BeforeTargets="CoreCompile"><ItemGroup>
                <AdditionalFiles Remove="$(CHOutput)/architecture.json"/>
                <AdditionalFiles Include="architecture.json"/>
                </ItemGroup></Target>""")
        case "discard":
            replace(
                folder / "Shell/Program.cs",
                'RequestReview q => sink.Send(q.Id, "review")',
                '_ => "unknown"',
            )
        case "array" | "action":
            field = (
                "int[] Items { get; init; } = [];"
                if case["change"] == "array"
                else "Action? Callback { get; init; }"
            )
            replace(
                core,
                "record RequestReview(int Id);",
                "record RequestReview(int Id) { public " + field + " }",
            )
        case None | "remove-policy" | "duplicate":
            pass
        case other:
            raise ValueError(other)
    return policy


def exercise(name, root):
    base = root / name
    demo = base / "Demo"
    shutil.copytree(ROOT / "Demo", demo, ignore=shutil.ignore_patterns("bin", "obj"))
    spec = mutate(name, demo)
    data = base / "architecture.yaml"
    if CASES[name].get("change") != "remove-policy":
        data.write_text(
            BASE
            if spec == yaml.safe_load(BASE)
            else yaml.safe_dump(spec, sort_keys=False)
        )
    if CASES[name].get("change") == "duplicate":
        data.write_text(BASE + "version: 1\n")
    source = hashlib.sha256()
    for path in sorted(demo.rglob("*")):
        if path.is_file():
            source.update(
                path.relative_to(demo).as_posix().encode()
                + b"\0"
                + path.read_bytes()
                + b"\0"
            )
    report = gate.evaluate(demo, data, base / "logs")
    report["fixtureSha256"] = source.hexdigest()
    exported = json.loads((base / "logs/report.sarif").read_text())["runs"][0]
    if exported["properties"]["decision"] != report["status"] or [
        d["ruleId"] for d in exported["results"]
    ] != [d["id"] for d in report["diagnostics"]]:
        raise RuntimeError("SARIF and JSON disagree in " + name)
    if name == "clean" and report["status"] == "pass":
        result = gate.dotnet(
            str(demo / "Shell/bin/Release/net11.0/Shop.Shell.dll")
        ).stdout.strip()
        if result != "orders=5 attempts=10 writes=5":
            raise RuntimeError(result)
        report["demo"] = result
    print(
        name,
        report["status"],
        sorted(set(d["id"] for d in report["diagnostics"])),
        flush=True,
    )
    return name, report


def execute(root, jobs):
    gate.prepare()
    with ThreadPoolExecutor(max_workers=jobs) as pool:
        return dict(pool.map(lambda k: exercise(k, root), CASES))


def reports(records):
    if set(CASES) != set(records):
        raise RuntimeError("Fixture inventory mismatch")
    counts = dict.fromkeys(gate.STATUS, 0)
    failed = []
    table = []
    pairs = 0
    labels = {0: "success", 1: "failed", None: "skipped"}
    for name, case in CASES.items():
        result = records[name]
        actual = sorted({d["id"] for d in result["diagnostics"]})
        expected, *ids = case["expect"]
        if result["status"] != expected or sorted(ids) != actual:
            failed.append(
                f"{name} expected {case['expect']}, got {result['status']} {actual}"
            )
        if "sameAs" in case:
            other = records[case["sameAs"]]
            if (
                other["fixtureSha256"] != result["fixtureSha256"]
                or other["specSha256"] == result["specSha256"]
            ):
                failed.append(f"{name} is not an isolated policy change")
            pairs += 1
        if result["status"] in ("pass", "review"):
            if (
                set(result["coverage"]) != set(gate.ROLES)
                or result["buildExit"] != 0
                or result["observedUses"] != result["expectedUses"]
            ):
                failed.append(f"{name} passed with incomplete evidence")
        counts[result["status"]] += 1
        table.append(
            "| "
            + " | ".join(
                [
                    name,
                    labels.get(result["buildExit"], "failed"),
                    result["status"],
                    ", ".join(actual) or "—",
                ]
            )
            + " |"
        )
    for case in (
        "forbidden-unused",
        "missing-purity",
        "disabled-analyzers",
        "swapped-policy",
        "callback-strict",
    ):
        if records[case]["buildExit"] != 0:
            failed.append(f"{case} must exercise a successful build")
    if failed:
        raise RuntimeError("\n".join(failed))
    total = len(records)
    summary = [
        "# POC-04 results",
        "",
        f"All {total} scenarios matched their expected decision and diagnostic IDs. {pairs} pairs changed only the specification.",
        "",
        "[Method](../README.md) · [Policy](../architecture.yaml) · [Fixture definitions](../cases.yaml) · [Evidence](evidence.json)",
        "",
        "| Pass | Block | Check failed | Review |",
        "|---:|---:|---:|---:|",
        "| "
        + " | ".join(
            str(counts[k]) for k in ["pass", "block", "check-failed", "review"]
        )
        + " |",
        "",
        "Build refers to the application build. Skipped means the gate stopped before compilation. A check failure indicates missing or unreliable evidence, including deliberate faults.",
        "",
        "| Scenario | Build | Gate | Diagnostic IDs |",
        "|---|---|---|---|",
        *table,
        "",
        "## Replays on identical source and project files",
        "",
        "| Baseline | Changed policy | Decision before | Decision after |",
        "|---|---|---|---|",
    ]
    for name, c in CASES.items():
        if "sameAs" in c:
            other = c["sameAs"]
            summary.append(
                f"| {other} | {name} | {records[other]['status']} | {records[name]['status']} |"
            )
    summary += [
        "",
        f"Clean Shell execution produced `{records['clean']['demo']}`. The harness does not execute any mutated application.",
        "",
    ]
    compact = {}
    for name, record in records.items():
        # Keep the full rule roster once. Preserve differences and all project-level receipts.
        snapshot = {**record, "coverage": {}}
        for role, item in record["coverage"].items():
            required = gate.BASE | (gate.PURITY if role == "Core" else set())
            snapshot["coverage"][role] = dict(
                policyMatched=item["policyMatched"],
                missing=sorted(required - set(item["rules"])),
                extra=sorted(set(item["rules"]) - required),
            )
        snapshot["expectedDecisionAndIds"] = CASES[name]["expect"]
        compact[name] = snapshot
    _, layers, contract = parse(BASE)
    evidence = dict(
        requiredRules=dict(all=sorted(gate.BASE), coreOnly=sorted(gate.PURITY)),
        counts=counts,
        cases=compact,
    )
    return {
        "outcomes.md": "\n".join(summary),
        "evidence.json": encode(evidence),
        "layers.json": encode(layers),
        "architecture.json": encode(contract),
        "unexpected-use.sarif": encode(gate.sarif(records["unexpected-use"])),
    }


def publish(records, check):
    outputs = reports(records)
    OUT.mkdir(exist_ok=True)
    for name, content in outputs.items():
        dest = OUT / name
        if check:
            if dest.read_text() != content:
                raise RuntimeError(f"Result drift: {name}")
        else:
            dest.write_text(content)
    print(outputs["outcomes.md"].splitlines()[2])


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--jobs", type=int, default=2, choices=range(1, 5))
    parser.add_argument(
        "--check",
        action="store_true",
        help="Compare against committed results without changing them",
    )
    args = parser.parse_args()
    work = ROOT / ".work"
    work.mkdir(exist_ok=True)
    root = Path(tempfile.mkdtemp(dir=work, prefix="suite-"))
    print("Run folder", root)
    publish(execute(root, args.jobs), args.check)
