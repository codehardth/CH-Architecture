"""Check every generated change and its reference: visible tests, held-out tests and the packaged gate."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

import lab

RESULTS = lab.HERE / "results"


def measure(job):
    root, tool, base, version, case, variant = job
    app = lab.candidate(base, root / case / variant, case, variant, version)
    visible, held_out = lab.suites(app, case, root / case / f"{variant}-tests")
    scans = [lab.scan(tool, app, policy) for policy in ("architecture.yaml", "solution.yaml")]
    status = max((s for s, _ in scans), key=("pass", "review", "block", "check-failed").index)
    unique = {json.dumps(f, sort_keys=True): f for _, found in scans for f in found}
    return dict(case=case, variant=variant, visible=visible, heldOut=held_out, gate=status,
                findings=list(unique.values()))


def problems(rows):
    for row in rows:
        want = lab.details(row["case"])
        label = f"{row['case']} {row['variant']}"
        if row["visible"] != "pass":
            yield f"{label}: visible tests {row['visible']}"
        if row["variant"] == "reference":
            if (row["heldOut"], row["gate"], row["findings"]) != ("pass", "pass", []):
                yield f"{label}: {row}"
        else:
            if row["gate"] != want["gate"] or sorted({f["rule"] for f in row["findings"]}) != want["rules"]:
                yield f"{label}: {row}"
            if row["heldOut"] != want["heldOut"]:
                yield f"{label}: held-out tests {row['heldOut']}"


def table(rows):
    pairs = {}
    for row in rows:
        pairs.setdefault(row["case"], {})[row["variant"]] = row
    lines = ["# AI03 outcomes", "", "| Case | Visible tests | Held-out tests | Gate | Rules | Corrected version |",
             "|---|---|---|---|---|---|"]
    for case, pair in pairs.items():
        bad, good = pair["generated"], pair["reference"]
        rules = ", ".join(sorted({f["rule"] for f in bad["findings"]})) or "none"
        lines.append(f"| {case} | {bad['visible']} | {bad['heldOut']} | {bad['gate']} | {rules} | "
                     f"{good['visible']}, {good['heldOut']}, gate {good['gate']} |")
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--case", action="append", help="check selected cases without comparing the snapshot")
    args = parser.parse_args()
    with TemporaryDirectory(prefix="ai03-") as folder:
        root = Path(folder)
        tool, base, version, _ = lab.install(args.feed, root)
        jobs = [(root, tool, base, version, c, v) for c in args.case or lab.names() for v in ("generated", "reference")]
        with ThreadPoolExecutor(4) as pool:
            rows = list(pool.map(measure, jobs))
    failures = list(problems(rows))
    evidence = json.dumps(rows, indent=2) + "\n"
    if args.case:
        pass
    elif args.write and not failures:
        RESULTS.mkdir(exist_ok=True)
        (RESULTS / "evidence.json").write_text(evidence)
        (RESULTS / "outcomes.md").write_text(table(rows))
    elif not failures and (RESULTS / "evidence.json").read_text() != evidence:
        failures.append("results/evidence.json differs from this run")
    print(table(rows))
    for failure in failures:
        print("FAIL", failure)
    return bool(failures)


if __name__ == "__main__":
    sys.exit(main())
