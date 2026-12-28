"""Exercise the real CLI against the two existing parsers and explicit failure expectations."""

from pathlib import Path
from tempfile import TemporaryDirectory
import json
import runpy
import subprocess
import sys

import yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
DLL = HERE / "Reader/bin/Release/net11.0/Reader.dll"
PROFILES = {"fcis": "research/fcis/poc-04", "gate": "research/fcis/poc-13"}
BASE = {
    k: (ROOT / folder / "architecture.yaml").read_text()
    for k, folder in PROFILES.items()
}
PARSE = {
    k: runpy.run_path(str(ROOT / folder / ("spec.py" if k == "fcis" else "gate.py")))[
        "parse"
    ]
    for k, folder in PROFILES.items()
}


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def expected(profile, text):
    """Project existing Python results into the public JSON shape."""
    if profile == "gate":
        checks = PARSE[profile](text)
        for slot in ("ws", "sse"):
            checks[slot]["action"] = checks[slot]["action"].capitalize()
        return checks
    doc, mapping, rules = PARSE[profile](text)
    result = {}
    for name, layer in mapping["Layers"].items():
        result[name.lower()] = dict(
            projectPath=doc["layers"][name]["project"],
            assembly=layer["Assembly"],
            namespace=layer["Namespace"],
            allowed=", ".join(layer["Allowed"]) or "None",
            expected=", ".join(layer["Expected"]) or "None",
        )
    result.update(
        immutability="Enforced" if mapping["Immutable"] else "Unchecked",
        unresolved=doc["enforcement"]["unresolved"].capitalize(),
        effects=dict(
            entryPoint=rules["Entry"],
            union=rules["Effect"],
            representation="Data" if rules["Data"] else "Unchecked",
        ),
        unions=dict(
            exhaustiveMatching="Required" if rules["Exhaustive"] else "Optional",
            allowDiscardPattern=not rules["NoFallback"],
            allowInfrastructureCases=not rules["NoInfrastructure"],
            allowMutableState=not rules["Immutable"],
        ),
    )
    return result


def change(doc, path, value):
    *parents, key = path.split(".")
    for parent in parents:
        doc = doc[parent]
    doc[key] = value


def cases():
    for profile, text in BASE.items():
        yield profile, "baseline", text, None
        yield profile, "reordered", yaml.safe_dump(
            yaml.safe_load(text), sort_keys=True
        ), None
        for v in ("2", '"1"', "true", "1.0"):
            yield profile, "version-" + v, text.replace(
                "version: 1", "version: " + v
            ), (4, "version")
        yield profile, "duplicate", text + "version: 1\n", (2, "version")
        yield profile, "unknown", text + "extra: {}\n", (3, "extra")
        yield profile, "multiple", text + "---\nversion: 1\n", (1, "$")
        yield profile, "empty", "", (1, "$")
        yield profile, "syntax", "version: [", (1, "$")
        yield profile, "oversize", "a" * 65537, (0, "$")
        yield profile, "bad-encoding", b"\xff\xfe", (0, "$")
        yield profile, "absent", None, (0, "$")
        yield profile, "sequence", "[]", (4, "$")
        yield profile, "tag", text.replace("version: 1", "version: !!int 1"), (
            1,
            "version",
        )
        yield profile, "anchor", text.replace("version: 1", "version: &v 1"), (
            1,
            "version",
        )

    # Replay the YAML-only deltas. Project and source edits belong to POC-04.
    historical = yaml.safe_load((ROOT / "research/fcis/poc-04/cases.yaml").read_text())

    def replay(name):
        case = historical[name]
        doc = (
            replay(case["sameAs"]) if "sameAs" in case else yaml.safe_load(BASE["fcis"])
        )
        for key, value in case.get("set", {}).items():
            change(doc, key, value)
        return doc

    for name, case in historical.items():
        if "set" in case:
            failure = {
                "invalid-key": (3, "enforcement.unresolve"),
                "invalid-edge": (6, "expectedUses.Core"),
            }.get(name)
            yield "fcis", "history-" + name, yaml.safe_dump(replay(name)), failure

    f = BASE["fcis"]
    yield "fcis", "nested-duplicate", f.replace(
        "purity: enforced", "purity: enforced\n    purity: enforced"
    ), (2, "layers.Core.purity")
    yield "fcis", "reverse-order", f.replace(
        "[Core, Infrastructure]", "[Infrastructure, Core]"
    ), None
    yield "fcis", "unclosed-list", f.replace(
        "dependencies: [Core]", "dependencies: [Core"
    ), (1, "$")
    g = BASE["gate"]
    yield "gate", "unclosed-map", g.replace("address: /socket", "address: {a"), (1, "$")
    yield "gate", "direction", g.replace("action: send", "action: publish"), (
        4,
        "checks.sse.action",
    )
    yield "gate", "nested-duplicate", g + "    action: send\n", (2, "checks.ws.action")
    yield "gate", "merge-key", g + "    <<: {}\n", (1, "checks.ws.<<")
    yield "gate", "depth", "version: 1\nchecks: " + "[" * 13 + "]" * 13, (
        1,
        "checks" + "[0]" * 12,
    )
    for slot in yaml.safe_load(g)["checks"]:
        doc = yaml.safe_load(g)
        del doc["checks"][slot]
        yield "gate", "missing-" + slot, yaml.safe_dump(doc), (3, "checks." + slot)
    for profile, changes in {
        "fcis": [
            ("layers.Core.purity", "unchecked", 4),
            ("layers.Core.dependencies", ["Core"], 6),
            (
                "layers.Shell.dependencies",
                ["Core", "Core"],
                6,
                "layers.Shell.dependencies[1]",
            ),
            ("layers.Shell.dependencies", ["Other"], 4, "layers.Shell.dependencies[0]"),
            ("layers.Core.project", "../Core.csproj", 5),
            ("layers.Infrastructure.project", "core/Core.csproj", 6),
            ("layers.Infrastructure.assembly", "shop.core", 6),
            ("layers.Infrastructure.namespace", "Shop.Core.Nested", 6),
            ("layers.Core.namespace", "Bad Name", 4),
            ("layers.Core.immutability", "disabled", 4),
            ("expectedUses.Core", ["Shell"], 6),
            ("expectedUses.Infrastructure", "Core", 4),
            ("effects.entryPoint", "Shop.Shell.Start", 6),
            ("effects.union", "Shop.CoreOther.Union", 6),
            ("effects.execution", "Core", 4),
            ("effects.representation", "unchecked", None),
            ("unions.exhaustiveMatching", "optional", None),
            ("unions.allowInfrastructureCases", True, None),
            ("unions.allowMutableState", True, None),
            ("unions.allowDiscardPattern", "false", 4),
            ("unions.allowMutableState", 1, 4),
            ("enforcement.unresolved", "ignore", 4),
            ("enforcement.unmappedProject", "warning", 4),
        ],
        "gate": [
            ("checks.backend.root", "../Demo", 5),
            ("checks.backend.policy", "/absolute/path", 5),
            ("checks.frontend.source", "src//index.ts", 5),
            ("checks.grpc.candidate", r"C:\tmp\example.proto", 5),
            ("checks.rest.response", " ./file", 5),
            ("checks.database.layer", "Unknown", 4),
            ("checks.database.layer", "Core", None),
            ("checks.sse.action", "receive", None),
            ("checks.ws.action", "Send", 4),
            ("checks.ws.address", "   ", 4),
            ("checks.grpc.policy", False, 4),
            ("checks.rest.candidate", None, 4),
            ("checks.frontend.policy", {}, 4),
            ("checks.ws.addition", "new", 3),
        ],
    }.items():
        for i, (path, value, number, *override) in enumerate(changes):
            doc = yaml.safe_load(BASE[profile])
            change(doc, path, value)
            failure = (
                (number, override[0] if override else path)
                if number is not None
                else None
            )
            yield profile, f"mutation-{i}-{path}", yaml.safe_dump(doc), failure


def verify(folder):
    models = {}
    failures = {}
    accepted = []
    for profile, name, text, failure in cases():
        key = profile + "/" + name
        path = folder / "input.yaml"
        path.unlink(missing_ok=True)
        if text is not None:
            path.write_bytes(text if isinstance(text, bytes) else text.encode())
        run = subprocess.run(
            ["dotnet", str(DLL), profile, str(path)],
            capture_output=True,
            text=True,
            timeout=15,
        )
        require(run.returncode in (0, 2) and not run.stderr, (key, run.stderr))
        output = json.loads(run.stdout)
        if failure is None:
            model = expected(profile, text)
            require(
                run.returncode == 0
                and output
                == dict(status="pass", version=1, profile=profile, model=model),
                (key, output, model),
            )
            if name == "baseline":
                models[profile] = model
            if name in ("reordered", "reverse-order"):
                require(models[profile] == model, key)
            accepted.append(key)
        else:
            number, field = failure
            diag = output.get("diagnostic", {})
            require(
                run.returncode == 2
                and set(output) == {"status", "diagnostic"}
                and output["status"] == "check-failed"
                and (diag.get("code"), diag.get("path")) == (f"SPEC{number:03}", field)
                and diag["line"] >= 1
                and diag["column"] >= 1
                and diag["message"],
                (key, output, failure),
            )
            if name in (
                "direction",
                "nested-duplicate",
                "duplicate",
                "unclosed-list",
                "unclosed-map",
            ):
                marker = {
                    "direction": "publish",
                    "nested-duplicate": "purity:" if profile == "fcis" else "action:",
                    "duplicate": "version:",
                    "unclosed-list": "[Core\n",
                    "unclosed-map": "{a",
                }[name]
                prefix = text[: text.rindex(marker)]
                require(
                    (diag["line"], diag["column"])
                    == (prefix.count("\n") + 1, len(prefix.split("\n")[-1]) + 1),
                    (key, diag),
                )
            failures[key] = diag
    require(len(accepted) == len(set(accepted)), "duplicate test names")
    return dict(
        accepted=len(accepted),
        rejected=len(failures),
        models=models,
        matchedPython=accepted,
        diagnostics=failures,
    )


if __name__ == "__main__":
    subprocess.run(
        ["dotnet", "restore", "Reader", "--locked-mode"], cwd=HERE, check=True
    )
    subprocess.run(
        ["dotnet", "build", "Reader", "-c", "Release", "--no-restore", "-m:1"],
        cwd=HERE,
        check=True,
    )
    with TemporaryDirectory() as temp:
        results = verify(Path(temp))
    target = HERE / "results/evidence.json"
    print(results["accepted"], "matched Python,", results["rejected"], "rejected")
    if sys.argv[1:] == ["--record"]:
        target.write_text(json.dumps(results, indent=2, sort_keys=True) + "\n")
    else:
        require(
            results == json.loads(target.read_text()),
            "Evidence changed. Review before re-recording.",
        )
