"""Compare the untouched strict analyzer with the bounded ownership experiment."""

import argparse
from collections import Counter
import csv
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile

import yaml

ROOT = Path(__file__).resolve().parent
REPO = ROOT.parent
SDK = "11.0.101"


def require(test, message):
    if not test:
        raise ValueError(message)


def dotnet(*args):
    return subprocess.run(
        ["dotnet", *args],
        cwd=ROOT,
        check=True,
        text=True,
        stdout=subprocess.PIPE,
        timeout=180,
        env=dict(
            os.environ,
            DOTNET_NOLOGO="1",
            DOTNET_CLI_UI_LANGUAGE="en-US",
            DOTNET_CLI_TELEMETRY_OPTOUT="1",
            DOTNET_PROCESSOR_COUNT="4",
        ),
    ).stdout.strip()


def inputs():
    config = yaml.safe_load((ROOT / "cases.yaml").read_text())
    original = json.loads((REPO / "poc-01/cases.json").read_text())
    with (REPO / "poc-05/results/replay.csv").open() as fp:
        replay = {r["case"]: r["source"] for r in csv.DictReader(fp)}
    expected = dict(config["replay"])
    history = {name: replay[name] for name in expected}
    sources = {name: original[name]["source"] for name in expected}
    for name, fixture in config["probes"].items():
        require(name.isidentifier() and name not in sources, name)
        expected[name] = fixture["expect"]
        sources[name] = (
            "using System; using System.Collections.Generic;\n"
            f"namespace Extra{name};\npublic class Case {{\n  {fixture['code']}\n}}\n"
        )
    require(len(history) == 15 and len(sources) == 48, "Fixture count changed")
    return sources, expected, history


def validate(rows, expected, history, sources):
    require(set(rows) == set(expected), "Probe discovery mismatch")
    for name, row in rows.items():
        require(row["candidate"] == expected[name], f"{name}: {row}")
        if name in history:
            require(row["strict"] == history[name], f"Baseline drift: {name}")
        for event in row["events"]:
            require(sources[name].startswith(event["operation"], event["offset"]), name)
        for d in row["baseline"]:
            if d["modeled"]:
                require(
                    d["message"].startswith(
                        (
                            "Outside analyzed source: System.Collections.Generic.List<int>.",
                            "Non-local write (strict policy): ",
                        )
                    ),
                    name,
                )

    def trace(name):
        return rows[name]["events"]

    pair = trace("BothContexts")
    require(
        trace("ReceiverBeforeValue")[0]["origin"] == "input:a", "Re-evaluated receiver"
    )
    require(len(trace("CyclicReturn")) == 2, "Cyclic escape did not converge")
    require(
        [e["status"] for e in pair] == ["pass", "block"]
        and pair[0]["offset"] == pair[1]["offset"]
        and pair[1]["path"] == "F -> Push",
        "Receiver context collapsed",
    )
    require(trace("IndirectList")[0]["path"] == "F -> Mutate", "Missing helper")
    require(
        trace("CrossTwoHelpers")[0]["path"] == "F -> First -> Second",
        "Missing nested helper",
    )
    require(trace("WrappedInput")[-1]["origin"] == "input:input", "Lost payload alias")
    require(trace("NestedInput")[0]["origin"] == "input:b.Values", "Lost member path")
    require(
        sum(e["reason"] == "returned mutable object" for e in trace("ReturnNested"))
        == 2,
        "Nested escape did not propagate",
    )
    require(
        trace("RetainOpaque")[-1]["status"] == "review",
        "Assumed ownership after escape",
    )
    for name in ("IgnoreOtherEffects", "Clock", "HiddenGetter", "Memory", "LocalSeed"):
        require(
            any(
                d["id"] == "FC012" and not d["modeled"] for d in rows[name]["baseline"]
            ),
            name,
        )


def outputs(rows, history):
    out = io.StringIO()
    writer = csv.writer(out, lineterminator="\n")
    writer.writerow(["case", "poc05", "strict", "candidate", "first_witness"])
    lines = [
        "# POC-06 · Alias and escape analysis",
        "",
        "[Method](../README.md) · [Evidence](evidence.json) · [CSV](matrix.csv)",
        "",
        f"All {len(rows)} candidate expectations matched. {len(history)} historical strict decisions matched POC-05. These are fixture checks, not a production accuracy estimate.",
        "",
        "| Run | Block | Review | Pass |",
        "|---|---:|---:|---:|",
    ]
    for field in ("strict", "candidate"):
        counts = Counter(r[field] for r in rows.values())
        lines.append(
            "| "
            + field
            + " | "
            + " | ".join(str(counts[v]) for v in ("block", "review", "pass"))
            + " |"
        )
    for title, selection in (
        ("POC-01 subset, including one unmarked control", history),
        ("New probes", sorted(set(rows) - set(history))),
    ):
        lines.extend(
            [
                "",
                "## " + title,
                "",
                "| Case | Strict | Candidate | Evidence |",
                "|---|---|---|---|",
            ]
        )
        for name in selection:
            r = rows[name]
            findings = [e for e in r["events"] if e["status"] == r["candidate"]]
            if findings:
                hit = findings[0]
                reason = f"{hit['path']} · {hit['reason']} · {hit['origin']}"
            elif r["candidate"] == "block":
                reason = next(
                    d["message"].split(". Pass values")[0]
                    for d in r["baseline"]
                    if d["id"] == "FC012" and not d["modeled"]
                )
            else:
                reason = "No unresolved write or escape"
            writer.writerow(
                [name, history.get(name, ""), r["strict"], r["candidate"], reason]
            )
            lines.append(
                "| "
                + " | ".join(
                    [name, r["strict"], r["candidate"], reason.replace("|", "\\|")]
                )
                + " |"
            )
    return {
        "matrix.csv": out.getvalue(),
        "outcomes.md": "\n".join(lines) + "\n",
        "evidence.json": json.dumps(rows, ensure_ascii=False, indent=2, sort_keys=True)
        + "\n",
    }


def main(check):
    require(dotnet("--version") == SDK, "Incorrect SDK")
    sources, expected, history = inputs()
    work = ROOT / ".work"
    work.mkdir(exist_ok=True)
    folder = Path(tempfile.mkdtemp(dir=work))
    src = folder / "inputs.json"
    dst = folder / "result.json"
    src.write_text(json.dumps(sources))
    print(dotnet("build", "Ownership.csproj", "-c", "Release", "--nologo"))
    engine = ROOT / "bin/Release/net11.0/Ownership.dll"
    dotnet(engine, src, dst)
    rows = json.loads(dst.read_text())
    validate(rows, expected, history, sources)
    dest = ROOT / "results"
    dest.mkdir(exist_ok=True)
    for file, content in outputs(rows, history).items():
        if check:
            require(
                (dest / file).read_bytes() == content.encode(),
                f"Changed result: {file}",
            )
        else:
            (dest / file).write_bytes(content.encode())
    print(
        f"{len(rows)} matched, {len(history)} replay decisions checked. Inputs in {src}"
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    main(parser.parse_args().check)
