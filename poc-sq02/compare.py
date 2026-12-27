"""Measure readback against the complete generic report, including multiplicities."""

from collections import Counter
import json
from pathlib import Path
import sys

from export import HERE, ENGINE, SOURCE, translate


def api_site(files, site, field):
    r = site["textRange"]
    return [
        files[site["component"]],
        r["startLine"],
        r["startOffset"],
        r["endLine"],
        r["endOffset"],
        site[field],
    ]


def normalize(files, issues, version):
    rows = []
    for x in issues:
        if x["externalRuleEngine"] != ENGINE:
            raise ValueError("Unexpected external rule engine")
        rows.append(
            [
                x["rule"],
                x["type"],
                x["severity"],
                x["cleanCodeAttribute"],
                x["impacts"],
                api_site(files, x, "message"),
                [
                    api_site(files, y, "msg")
                    for flow in x["flows"]
                    for y in flow["locations"]
                ],
            ]
        )
    return dict(
        server=version,
        files=sorted(files.values()),
        issues=sorted(rows, key=lambda row: row[-2]),
    )


def report_site(site):
    r = site["textRange"]
    return [
        site["filePath"],
        r["startLine"],
        r["startColumn"],
        r["endLine"],
        r["endColumn"],
        site["message"],
    ]


def expected(report):
    rows = []
    rules = {r["id"]: r for r in report["rules"]}
    for issue in report["issues"]:
        rule = rules[issue["ruleId"]]
        rows.append(
            [
                "external_" + rule["engineId"] + ":" + rule["id"],
                rule["type"],
                rule["severity"],
                rule["cleanCodeAttribute"],
                rule["impacts"],
                report_site(issue["primaryLocation"]),
                [report_site(y) for y in issue["secondaryLocations"]],
            ]
        )
    return rows


def bag(rows):
    return Counter(json.dumps(r, sort_keys=True) for r in rows)


def measure(report, snapshot):
    target = expected(report)
    actual = snapshot["issues"]
    indexed = sorted(
        str(f.relative_to(SOURCE / "Demo")) for f in (SOURCE / "Demo").glob("*/*.cs")
    )
    if not snapshot["server"] or snapshot["files"] != indexed:
        raise ValueError("Unexpected file coverage")

    def primary(rows):
        return bag(row[:-1] for row in rows)

    def secondary(rows):
        return bag([*row[:-1], loc] for row in rows for loc in row[-1])

    if primary(actual) - primary(target) or secondary(actual) - secondary(target):
        raise ValueError("Unexpected issue data or duplicates")
    return dict(
        primary=len(actual),
        secondary=secondary(actual).total(),
        complete=bag(actual) == bag(target),
    )


def current():
    report = translate(
        json.loads((SOURCE / "results/traces.json").read_text()), SOURCE / "Demo"
    )
    if report != json.loads((HERE / "results/report.json").read_text()):
        raise ValueError("Stale report")
    return report


if __name__ == "__main__":
    report = current()
    if len(sys.argv) == 2:
        measured = measure(report, json.loads(Path(sys.argv[1]).read_text()))
        print(measured)
        sys.exit(0 if measured["complete"] else 2)
    if len(sys.argv) != 1:
        sys.exit(2)
    for mode, p, s, ok in [
        ("relative", 0, 0, False),
        ("absolute", 29, 9, False),
        ("single", 29, 37, True),
    ]:
        snapshot = json.loads((HERE / "results" / (mode + ".json")).read_text())
        measured = measure(report, snapshot)
        print(mode, measured)
        if measured != dict(primary=p, secondary=s, complete=ok):
            sys.exit(2)
