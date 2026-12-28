"""Compile the same probes under two policies. Expectations stay in this process."""

import argparse
from collections import Counter
from copy import deepcopy
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

import yaml

ROOT = Path(__file__).resolve().parent
ENGINES = {
    "dotnet": ["dotnet", "bin/Release/net11.0/Inspector.dll"],
    "typescript": ["node", "inspect.mjs"],
}
LAYERS = {"Core", "Shell", "Infrastructure"}
BLOCK = {"MQ001", "MQ002", "MQ003"}
RULES = BLOCK | {"MQ001U"}


def require(ok, message):
    if not ok:
        raise ValueError(message)


class Unique(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        obj = super().construct_mapping(node, deep)
        require(len(obj) == len(node.value), f"Duplicate YAML key near {node.start_mark}")
        return obj


def load(name):
    return yaml.load(Path(name).read_text(), Loader=Unique)


def validate(policy):
    require(
        set(policy) == {"version", "layers", "providers"}
        and type(policy["version"]) is int
        and policy["version"] == 1,
        "Unsupported policy",
    )
    layers = policy["layers"]
    require(set(layers) == LAYERS, "Layer inventory")
    for name, layer in layers.items():
        require(
            set(layer) == {"broker", "dependsOn"} and type(layer["broker"]) is bool,
            f"Bad layer {name}",
        )
        deps = layer["dependsOn"]
        require(
            isinstance(deps, list) and len(deps) == len(set(deps)) and set(deps) <= LAYERS - {name},
            f"Bad dependency in {name}",
        )
    require(
        not layers["Core"]["broker"] and not layers["Core"]["dependsOn"],
        "Core must stay independent",
    )
    seen = {"assemblies": set(), "packages": set()}
    for name, provider in policy["providers"].items():
        require(set(provider) == set(seen) and any(provider.values()), f"Empty provider {name}")
        for kind, entries in provider.items():
            require(isinstance(entries, list), kind)
            for entry in entries:
                require(
                    isinstance(entry, str) and entry.strip() and entry.lower() not in seen[kind],
                    f"Empty or ambiguous {kind} entry {entry}",
                )
                seen[kind].add(entry.lower())
    require(all(seen.values()), "Missing broker inventory")


def guard_tests(policy):
    for keys, value in [
        (("layers", "Shell", "broker"), "false"),
        (("layers", "Core", "broker"), True),
        (("layers", "Shell", "dependsOn"), ["Unknown"]),
        (("providers", "kafka", "packages"), ["amqplib"]),
        (("providers", "kafka", "assemblies"), ["RabbitMQ.Client"]),
    ]:
        bad = deepcopy(policy)
        group, name, key = keys
        bad[group][name][key] = value
        try:
            validate(bad)
        except ValueError:
            continue
        raise ValueError(f"Accepted invalid policy {keys}")
    try:
        yaml.load("version: 1\nversion: 1", Loader=Unique)
    except ValueError:
        return
    raise ValueError("Accepted duplicate YAML key")


def expand(group):
    probes, expected = {}, {}
    for name, item in group.items():
        require(
            re.fullmatch("[a-z][a-z0-9-]*", name)
            and set(item) == {"source", "expect"}
            and item["source"].strip()
            and item["expect"],
            f"Invalid fixture {name}",
        )
        for layer, rules in item["expect"].items():
            key = name + "-" + layer.lower()
            require(
                layer in LAYERS
                and key not in probes
                and isinstance(rules, list)
                and set(rules) <= RULES
                and len(set(rules)) == len(rules),
                key,
            )
            probes[key] = dict(layer=layer, source=item["source"])
            expected[key] = set(rules)
    require(probes, "Empty fixture set")
    return probes, expected


def inspect(engine, policy, probes, where):
    where.mkdir()
    source, output = where / "input.json", where / "output.json"
    source.write_text(json.dumps(dict(policy=policy, cases=probes)))
    subprocess.run([*ENGINES[engine], source, output], check=True, timeout=120)
    results = json.loads(output.read_text())
    require(results.keys() == probes.keys(), f"{engine} coverage mismatch")
    for key, findings in results.items():
        probe = probes[key]
        filename = probe["layer"] + ".cs" if engine == "dotnet" else key + ".ts"
        for hit in findings:
            require(hit["rule"] in RULES and hit["file"] == filename and hit["reason"], key)
            lines = probe["source"].splitlines(keepends=True)
            line, col = hit["line"] - 1, hit["column"] - 1
            require(0 <= line < len(lines) and 0 <= col < len(lines[line]), key)
            excerpt = lines[line][col:] + "".join(lines[line + 1 :])
            require(hit["text"] and excerpt.startswith(hit["text"]), f"{key} incorrect span")
    return results


def verdict(rules):
    return "block" if rules & BLOCK else "review" if rules else "pass"


def verify(policy, groups, work):
    guard_tests(policy)
    control = deepcopy(policy)
    control["layers"]["Shell"]["broker"] = True
    validate(control)
    require(groups.keys() == ENGINES.keys(), "Missing language")
    rows = {}
    for engine in ENGINES:
        probes, expected = expand(groups[engine])
        normal = inspect(engine, policy, probes, work / f"{engine}-normal")
        relaxed = inspect(engine, control, probes, work / f"{engine}-control")
        for key, probe in probes.items():
            hits = normal[key]
            rules = {h["rule"] for h in hits}
            require(rules == expected[key], f"{engine}/{key} expected {expected[key]}, got {hits}")
            require(
                relaxed[key] == [h for h in hits if h["rule"] != "MQ003"],
                f"Unexpected policy sensitivity in {engine}/{key}",
            )
            row = dict(
                layer=probe["layer"],
                sourceSha256=sha256(probe["source"].encode()).hexdigest(),
                status=verdict(rules),
                findings=hits,
            )
            if hits != relaxed[key]:
                require(probe["layer"] == "Shell" and not relaxed[key], key)
                row["allowShellBroker"] = dict(status="pass", findings=[])
            rows[engine + "/" + key] = row
    require(any("allowShellBroker" in r for r in rows.values()), "Control had no effect")
    return rows


def reports(rows):
    changes = sum("allowShellBroker" in v for v in rows.values())
    title = f"{len(rows)} matched probes. Allowing direct SDK use in Shell changed {changes} blocks to passes."
    print(title)
    md = [
        "# POC-MQ01 · Messaging boundaries",
        "",
        "[Method](../README.md) · [Cases](../cases.yaml) · [Diagnostics](evidence.json)",
        "",
        title + " All other findings were identical.",
        "",
        "| Language | Block | Review | Pass |",
        "|---|---:|---:|---:|",
    ]
    for engine in ENGINES:
        counts = Counter(v["status"] for k, v in rows.items() if k.startswith(engine + "/"))
        md.append(f'| {engine} | {counts["block"]} | {counts["review"]} | {counts["pass"]} |')
        print(md[-1])
    md += [
        "",
        "## Decisions",
        "",
        "Each row is a source and layer pair. A block takes precedence over review.",
        "",
        "| Probe | Layer | Default | Rules | Allow Shell SDK |",
        "|---|---|---|---|---|",
    ]
    for key, row in rows.items():
        rules = ", ".join(sorted({h["rule"] for h in row["findings"]})) or "—"
        decision = row["status"]
        other = "pass" if "allowShellBroker" in row else decision
        md.append(f'| {key.rsplit("-", 1)[0]} | {row["layer"]} | {decision} | {rules} | {other} |')
    return {
        "outcomes.md": "\n".join(md) + "\n",
        "evidence.json": json.dumps(rows, indent=2, ensure_ascii=False, sort_keys=True) + "\n",
    }


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true", help="Compare both reports byte for byte")
    args = parser.parse_args()
    os.chdir(ROOT)
    policy = load("architecture.yaml")
    validate(policy)
    subprocess.run(
        ["dotnet", "restore", "--locked-mode", "--disable-build-servers"], check=True, timeout=300
    )
    subprocess.run(
        ["dotnet", "build", "-c", "Release", "--no-restore", "--disable-build-servers"],
        check=True,
        timeout=180,
    )
    Path(".work").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=ROOT / ".work") as work:
        rows = verify(policy, load("cases.yaml"), Path(work))
    for name, content in reports(rows).items():
        target = Path("results") / name
        if args.check:
            require(target.read_bytes() == content.encode(), f"Evidence mismatch in {target}")
        else:
            target.parent.mkdir(exist_ok=True)
            target.write_bytes(content.encode())


if __name__ == "__main__":
    try:
        main()
    except (
        ValueError,
        TypeError,
        KeyError,
        AttributeError,
        OSError,
        yaml.YAMLError,
        subprocess.SubprocessError,
    ) as e:
        print("CHECK FAILED — " + str(e), file=sys.stderr)
        sys.exit(2)
