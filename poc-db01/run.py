"""Drive both symbol inspectors and keep the independent expectations outside them."""

import argparse
import copy
import hashlib
from collections import Counter

import json
import os
import sys
from pathlib import Path
import subprocess
import tempfile
import yaml

ROOT = Path(__file__).resolve().parent


def encode(x):
    return json.dumps(x, ensure_ascii=False, sort_keys=True, indent=2) + "\n"


def csharp(items):
    return {
        key: dict(
            layer=v["layer"],
            source=(
                "#nullable enable\nusing System;\nusing System.Collections.Generic;\nusing System.Linq;\n"
                + v.get("uses", "")
                + "\nnamespace Shop."
                + v["layer"]
                + ";\n"
                + v.get("types", "")
                + "\npublic static class Probe\n{\n    "
                + v.get("code", "")
                + "\n}\n"
            ),
        )
        for key, v in items.items()
    }


def run_engine(command, work, policy, cases, key):
    src = work / (key + "-input.json")
    dst = work / (key + "-findings.json")
    src.write_text(encode(dict(policy=policy, cases=cases)))
    subprocess.run([*command, src, dst], check=True, timeout=120)
    return json.loads(dst.read_text())


class Unique(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        result = super().construct_mapping(node, deep)
        if len(result) != len(node.value):
            raise ValueError("Duplicate key in YAML")
        return result


def load(name):
    return yaml.load(Path(name).read_text(), Loader=Unique)


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def validate(policy):
    require(
        type(policy["version"]) == int and policy["version"] == 1, "Invalid version"
    )
    require(
        set(policy)
        == {
            "version",
            "layers",
            "providers",
            "reviewCoreDispatch",
            "persistenceAttributes",
        },
        "Unknown policy keys",
    )
    layers = policy["layers"]
    require(set(layers) == {"Core", "Infrastructure", "Shell"}, "Layer mismatch")
    require(
        policy["reviewCoreDispatch"] is True and policy["persistenceAttributes"],
        "Missing guard",
    )
    for name, layer in layers.items():
        require(
            set(layer) == {"drivers", "dependsOn"} and type(layer["drivers"]) == bool,
            name,
        )
        deps = layer["dependsOn"]
        require(
            type(deps) == list
            and set(deps) <= set(layers) - {name}
            and len(deps) == len(set(deps)),
            name,
        )
    require(
        set(policy["providers"]) == {"ado", "ef", "mongo", "postgres", "redis"},
        "Provider inventory",
    )
    for group in ("packages", "assemblies"):
        names = [s for p in policy["providers"].values() for s in p[group]]
        require(
            names
            and all(type(s) == str and s for s in names)
            and len(set(names)) == len(names),
            group,
        )


def decide(events):
    if any(e["rule"] in {"DB001", "DB002", "DB003"} for e in events):
        return "block"
    return "review" if events else "pass"


def check_outputs(sources, findings):
    require(sources.keys() == findings.keys(), "Missing result")
    for key, items in findings.items():
        for item in items:
            require(item["rule"] in {"DB001", "DB002", "DB003", "DB001U"}, key)
            line = sources[key]["source"].splitlines()[item["line"] - 1]
            require(
                line[item["column"] - 1 :].startswith(item["text"]),
                key + " source mismatch",
            )


def test_guards(policy):
    for where, key, value in [
        ("layers", "Core", {"drivers": False, "dependsOn": ["Unknown"]}),
        ("providers", "redis", policy["providers"]["mongo"]),
    ]:
        p = copy.deepcopy(policy)
        p[where][key] = value
        try:
            validate(p)
        except ValueError:
            continue
        raise ValueError("Unexpected policy acceptance")
    try:
        yaml.load("mode: 1\nmode: 2", Loader=Unique)
    except ValueError:
        return
    raise ValueError("Duplicate key accepted")


def reports(rows, comparison):
    lines = [
        "# POC-DB01 · Database access and dependency checks",
        "",
        "[Method](../README.md) · [Policy](../architecture.yaml) · [Cases](../cases.yaml) · [Diagnostics](evidence.json)",
        "",
        "All 48 labeled outcomes matched. The results below use the normal policy. The stricter run reuses the same source bytes.",
        "",
        "| Inspector | Block | Review | Pass |",
        "|---|---:|---:|---:|",
    ]
    for language in ("dotnet", "typescript"):
        counts = Counter(
            v["status"] for v in rows.values() if v["language"] == language
        )
        lines.append(
            "| "
            + " | ".join(
                [language] + [str(counts[k]) for k in ["block", "review", "pass"]]
            )
            + " |"
        )
    lines += [
        "",
        "## Policy control",
        "",
        "Disallowing direct drivers in Infrastructure changed "
        + str(len(comparison))
        + " adapter probes from pass to block. All other verdicts stayed fixed. The JSON records source hashes and both sets of findings for the changed probes.",
        "",
        "## Per-case results",
        "",
        "| Case | Layer | Decision | Rules | First finding |",
        "|---|---|---|---|---|",
    ]
    for name, r in rows.items():
        hits = r["findings"]
        rules = ", ".join(sorted(set(i["rule"] for i in hits))) or "—"
        finding = next(
            (d for d in hits if d["rule"] == "DB001"), hits[0] if hits else None
        )
        where = (
            "—"
            if not finding
            else finding["reason"]
            + " at "
            + finding["file"]
            + "#"
            + str(finding["line"])
        )
        lines.append(
            "| " + " | ".join([name, r["layer"], r["status"], rules, where]) + " |"
        )
    return {
        "outcomes.md": "\n".join(lines) + "\n",
        "evidence.json": encode(dict(normal=rows, strictChanges=comparison)),
    }


def prepare():
    require(
        subprocess.check_output(["dotnet", "--version"], text=True).strip()
        == "11.0.101",
        "SDK mismatch",
    )
    subprocess.run(
        ["dotnet", "restore", "--locked-mode"],
        check=True,
        stdout=sys.stderr,
        timeout=240,
    )
    subprocess.run(
        ["dotnet", "build", "--no-restore", "-c", "Release"],
        check=True,
        stdout=sys.stderr,
        timeout=180,
    )
    commands = {
        "dotnet": ["dotnet", "bin/Release/net11.0/Inspector.dll"],
        "typescript": ["node", "inspect.mjs"],
    }
    Path(".work").mkdir(exist_ok=True)
    work = Path(tempfile.mkdtemp(dir=".work")).resolve()
    return commands, work


def scan(file, layer):
    policy = load("architecture.yaml")
    validate(policy)
    source = file.read_text()
    require(
        file.suffix in {".ts", ".cs"} and source.strip(),
        "Expected a nonempty .cs or .ts file",
    )
    require(layer in policy["layers"], "Provide --layer Core, Shell or Infrastructure")
    commands, work = prepare()
    key = "typescript" if file.suffix == ".ts" else "dotnet"
    items = {"input": dict(layer=layer, source=source)}
    findings = run_engine(commands[key], work, policy, items, key)["input"]
    status = decide(findings)
    print(
        encode(dict(status=status, layer=layer, source=file.name, findings=findings)),
        end="",
    )
    return {"block": 1, "review": 3, "pass": 0}[status]


def suite(check):
    p = load("architecture.yaml")
    validate(p)
    test_guards(p)
    trials = load("cases.yaml")
    strict = copy.deepcopy(p)
    strict["layers"]["Infrastructure"]["drivers"] = False
    validate(strict)
    commands, work = prepare()
    print("Generated source and evidence", work, flush=True)
    rows, changed = {}, {}
    for language, cmd in commands.items():
        cases = trials[language]
        sources = (
            csharp(cases)
            if language == "dotnet"
            else {k: dict(layer=v["layer"], source=v["code"]) for k, v in cases.items()}
        )
        require(
            all(x["layer"] in p["layers"] for x in sources.values()),
            "Unclassified layer",
        )
        normal = run_engine(cmd, work, p, sources, language)
        alternate = run_engine(cmd, work, strict, sources, language + "-strict")
        check_outputs(sources, normal)
        check_outputs(sources, alternate)
        for key, s in sources.items():
            require(key not in rows, "Duplicate fixture")
            findings = normal[key]
            case = cases[key]
            status = decide(findings)
            require(status == case["expect"], f"{key} {findings}")
            if status != "pass":
                require(case["rule"] in {e["rule"] for e in findings}, key)
            sha = hashlib.sha256(s["source"].encode()).hexdigest()
            rows[key] = dict(
                language=language,
                layer=s["layer"],
                status=status,
                sourceSha256=sha,
                findings=findings,
            )
            if s["layer"] == "Infrastructure":
                require(
                    status == "pass"
                    and decide(alternate[key]) == "block"
                    and any(e["rule"] == "DB001" for e in alternate[key]),
                    key,
                )
                changed[key] = dict(
                    sourceSha256=sha, status="block", findings=alternate[key]
                )
            else:
                require(findings == alternate[key], "Unexpected drift: " + key)
    require(len(rows) == 48 and len(changed) == 8, "Case count")
    require(
        any(
            e.get("owner") == "Flush"
            for e in rows["private-helper"]["findings"]
            if e["rule"] == "DB001"
        ),
        "Hidden access",
    )
    for a, b in [
        ("redis-write", "infra-redis"),
        ("mongo-write", "infra-mongo"),
        ("ts-pg-read", "ts-infra-pg"),
        ("ts-mongo-write", "ts-infra-mongo"),
        ("ts-redis-read", "ts-infra-redis"),
    ]:
        require(cases_identical(trials, rows, a, b), a + " control drift")
    Path("results").mkdir(exist_ok=True)
    for name, content in reports(rows, changed).items():
        destination = Path("results") / name
        if check:
            require(
                destination.read_bytes() == content.encode(), f"Result drift: {name}"
            )
        else:
            destination.write_bytes(content.encode())
    print(
        "48 decisions verified on normal and strict policies",
        Counter(x["status"] for x in rows.values()),
    )


def cases_identical(trials, rows, a, b):
    cases = trials[rows[a]["language"]]
    return (
        cases[a]["code"] == cases[b]["code"]
        and rows[a]["status"] == "block"
        and rows[b]["status"] == "pass"
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--scan", type=Path)
    parser.add_argument("--layer")
    args = parser.parse_args()
    file = args.scan.resolve() if args.scan else None
    os.chdir(ROOT)
    try:
        if file:
            require(not args.check, "Choose --check or --scan")
            sys.exit(scan(file, args.layer))
        require(not args.layer, "--layer requires --scan")
        suite(args.check)
    except (
        ValueError,
        KeyError,
        TypeError,
        OSError,
        subprocess.SubprocessError,
        yaml.YAMLError,
    ) as exc:
        print(encode({"status": "check-failed", "error": str(exc)}), file=sys.stderr)
        sys.exit(2)
