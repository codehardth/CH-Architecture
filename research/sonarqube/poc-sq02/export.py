"""Translate a POC-05 scan report to SonarQube generic external issues."""

import argparse
import json
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parents[1] / "fcis/poc-05"
ENGINE = "ch-architecture"
POLICY = {
    "FC012": ("block", "Prohibited Core effect", "MAJOR", "HIGH"),
    "FC012U": ("review", "Unverified Core operation", "MINOR", "LOW"),
}


def rule(code):
    verdict, name, severity, impact = POLICY[code]
    return dict(
        id=code,
        engineId=ENGINE,
        name=name,
        description=f"{name}. CH policy action is {verdict}. Inspect the linked call path.",
        cleanCodeAttribute="MODULAR",
        type="CODE_SMELL",
        severity=severity,
        impacts=[dict(softwareQuality="MAINTAINABILITY", severity=impact)],
    )


def location(root, site, message):
    file = site["file"]
    path = (root / file).resolve(strict=True)
    if (
        not path.is_relative_to(root)
        or path.relative_to(root).as_posix() != file
        or "\\" in file
    ):
        raise ValueError(f"Unsafe path {file}")
    lines = path.read_text(encoding="utf-8-sig").splitlines()
    line, column = site["line"], site["column"]
    if type(line) is not int or type(column) is not int or not 1 <= line <= len(lines):
        raise ValueError(site)
    # Roslyn positions count UTF-16 units. Highlight one whole scalar.
    start = 0
    for char in lines[line - 1]:
        end = start + (2 if ord(char) > 0xFFFF else 1)
        if start == column - 1:
            return dict(
                filePath=file,
                message=message,
                textRange=dict(
                    startLine=line, endLine=line, startColumn=start, endColumn=end
                ),
            )
        start = end
    raise ValueError(site)


def verdict(statuses):
    return (
        "block" if "block" in statuses else "review" if "review" in statuses else "pass"
    )


def translate(data, root):
    root = root.resolve(strict=True)
    # The committed evidence keeps several runs. scan.py writes a single one.
    run = data["default"] if "default" in data else data
    if run["status"] == "check-failed":
        raise ValueError("Scan failed: " + run.get("message", "no reason given"))
    entries = run["entries"]
    if not entries or run["status"] != verdict([x["status"] for x in entries.values()]):
        raise ValueError("Incomplete run")
    issues = []
    for label, entry in sorted(entries.items()):
        statuses = []
        for finding in entry["issues"]:
            if finding["resolved"] is not False:
                raise ValueError("Expected unresolved default-profile findings")
            code = finding["id"]
            status = POLICY[code][0]
            statuses.append(status)
            owner = entry["entry"]
            chain = []
            for hop in finding["path"]:
                if hop["from"] != owner:
                    raise ValueError("Broken call chain")
                owner = hop["to"]
                chain.append(location(root, hop["site"], f'{hop["kind"]} → {owner}'))
            if owner != finding["owner"] or not finding["detail"].strip():
                raise ValueError("Missing terminal evidence")
            chain.append(location(root, finding["site"], finding["detail"]))
            primary = chain[0]
            primary["message"] = f'[{status}] {label} | {finding["detail"]}' + (
                " | " + primary["message"] if len(chain) > 1 else ""
            )
            issues.append(
                dict(ruleId=code, primaryLocation=primary, secondaryLocations=chain[1:])
            )
        if entry["status"] != verdict(statuses):
            raise ValueError(f"Inconsistent entry {label}")
    return dict(rules=[rule(code) for code in POLICY], issues=issues)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", type=Path, default=SOURCE / "results/traces.json")
    parser.add_argument("--root", type=Path, default=SOURCE / "Demo")
    args = parser.parse_args()
    try:
        report = translate(json.loads(args.input.read_text()), args.root)
    except (ValueError, TypeError, KeyError, AttributeError, OSError) as error:
        print("check-failed", error, file=sys.stderr)
        return 2
    print(json.dumps(report, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
