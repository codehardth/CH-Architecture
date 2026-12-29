"""Match SonarQube and ch-arch findings by cause and line. Needs no server.

Use --write to refresh results/outcomes.md after reviewing new evidence.
"""

from collections import Counter
import json
from pathlib import Path
import re
import sys

from stage import cases, fingerprint

HERE = Path(__file__).resolve().parent
# SonarQube rule -> the ch-arch detail that states the same problem. Reviewed against the saved messages.
SAME_CAUSE = {
    "S6354": r"System\.DateTime(Offset)?\.(Now|UtcNow|Today)\b",
    "S106": r"System\.Console\.Write",
    "S1449": r"string\.ToUpper\(\)",
    "S4056": r"string\.ToUpper\(\)",
    "S2245": r"System\.Random\.",
}
# Every other rule in the evidence, reviewed as reporting something ch-arch does not restrict.
OTHER_CAUSE = {
    "S121": "Missing braces",
    "S1451": "File header",
    "S1751": "Loop that runs once",
    "S2681": "Misleading loop indentation",
    "S3257": "Redundant type",
    "S3990": "Assembly attribute",
    "S3992": "Assembly attribute",
    "S6562": "DateTimeKind when creating a date",
    "S1104": "Public field",
    "S1118": "Utility class constructor",
    "S1121": "Assignment inside an expression",
    "S1128": "Unused import",
    "S122": "Several statements on a line",
    "S109": "Magic number",
    "S1854": "Unused assignment",
    # About the declaration. SQ01 also found that it says nothing about reading the field from Core.
    "S2223": "Visible static field",
    "S2357": "Public field",
    "S3242": "More general parameter type",
    "S3872": "Parameter named like its method",
    "S3874": "Use of ref",
    "S3898": "Missing IEquatable",
    "S3956": "Public List type",
    "S4069": "Operator without a named method",
    "S6563": "UTC when recording a time",
    "S6566": "DateTimeOffset over DateTime",
    "S9415": "Local function can be static",
}
VIOLATION, CONTROL = {"effect", "block"}, {"pure", "pass"}


# SonarScanner also imports what the .NET build reports. SonarQube did not find these.
DOTNET = {"CA2211", "CS8603", "CS8618"}


def rule(issue):
    return issue[2].split(":", 1)[1]


def is_ch(issue):
    return rule(issue).startswith("FC012")


def is_dotnet(issue):
    return issue[2].startswith("external_roslyn:")


def same(native, ch):
    """The same file and line, and a rule reviewed as stating the same cause."""
    if native[:2] != ch[:2]:
        return False
    pattern = SAME_CAUSE.get(rule(native))
    return pattern is not None and re.search(pattern, ch[3]) is not None


def pairs(native, ch):
    return [(n, c) for n in native for c in ch if same(n, c)]


def case_files():
    return {f"Core/{name}{'.g' if name == 'purity/Generated' else ''}.cs": label for name, (label, _) in cases().items()}


def detected(findings):
    return {f[0] for f in findings}


def study(evidence):
    labels = case_files()
    runs = evidence["runs"]
    ch = evidence["ch"]
    if evidence["cases"] != fingerprint():
        raise ValueError("The cases changed after the scan. Run lab.py again")
    others = {name: [i for i in run["issues"] if not is_ch(i)] for name, run in runs.items()}
    native = {name: [i for i in found if not is_dotnet(i)] for name, found in others.items()}
    for issue in (i for found in others.values() for i in found):
        if is_dotnet(issue):
            if rule(issue) not in DOTNET:
                raise ValueError(f"Review rule {rule(issue)} before matching: {issue[3]}")
        elif rule(issue) not in SAME_CAUSE and rule(issue) not in OTHER_CAUSE:
            raise ValueError(f"Review rule {rule(issue)} before matching: {issue[3]}")
    if any(f[0] not in labels for f in ch):
        raise ValueError("A finding is outside the labeled cases")
    violations = {f for f, label in labels.items() if label in VIOLATION}
    controls = {f for f, label in labels.items() if label in CONTROL}
    levels = {}
    for name in ("default", "comprehensive", "all"):
        matched = pairs(native[name], ch)
        near = [(n, c) for n in native[name] for c in ch if n[:2] == c[:2]]
        # A rule about a restricted cause that ch-arch did not report there is a gap in ch-arch.
        alone = [n for n in native[name] if rule(n) in SAME_CAUSE and not any(n is m for m, _ in matched)]
        levels[name] = dict(
            issues=len(native[name]),
            sameLine=len({tuple(c) for _, c in near}),
            sameCause=len({tuple(c) for _, c in matched}),
            violations=len(detected(n for n, _ in matched) & violations),
            controls=len(detected(n for n, _ in matched) & controls),
            alone=len(detected(alone) & violations),
            dotnet=len(others[name]) - len(native[name]),
        )
    key = lambda i: (i[0], i[1], rule(i) if ":" in i[2] else i[2], i[3])
    imports = {}
    for name in ("advisory", "report", "twice"):
        kept = Counter(key(i) for i in runs[name]["issues"] if is_ch(i))
        want = Counter(key(i) for i in ch)
        imports[name] = dict(
            imported=kept.total(),
            located=sum(min(count, kept[k]) for k, count in want.items()),
            repeated=sum(max(0, kept[k] - count) for k, count in want.items()),
            nativeKept=Counter(map(tuple, others[name])) == Counter(map(tuple, others["all"])),
        )
    blocked = detected(f for f in ch if f[2] == "FC012")
    return dict(
        cases=len(labels), violations=len(violations), controls=len(controls), ch=len(ch),
        chViolations=len(detected(ch) & violations), chBlocked=len(blocked & violations),
        controlBlocked=len(blocked & controls), controlReview=len((detected(ch) - blocked) & controls),
        levels=levels, imports=imports,
        rules=Counter(rule(n) for n, _ in {(tuple(n), n[0]) for n, _ in pairs(native["all"], ch)}),
        package=runs["package"], gates=sorted({r["gate"] for r in runs.values()}),
    )


def report(evidence):
    s = study(evidence)
    profiles = evidence["profiles"]
    names = dict(zip(("default", "comprehensive", "all"), profiles.items()))
    out = [
        "# POC-SQ04 · SonarQube and ch-arch on the same code", "",
        "[Experiment](../README.md) · [Evidence](evidence.json) · [Matching rules](../match.py)", "",
        f"SonarQube Community Build {evidence['server']}. {s['cases']} labeled C# cases with {s['violations']} violations and {s['controls']} clean controls. The other cases are opaque or policy choices and are not scored.", "",
        "## Violations found", "",
        "A SonarQube finding counts only when its rule states the same cause on the same line. The cases were used to develop ch-arch, so they cannot show what ch-arch misses.", "",
        "| SonarQube profile | Active C# rules | Violations found by SonarQube | Found by ch-arch | Only ch-arch | Only SonarQube |",
        "|---|---:|---:|---:|---:|---:|",
    ]
    for name, (profile, count) in names.items():
        level = s["levels"][name]
        out.append(f"| {profile} | {count} | {level['violations']} | {s['chViolations']} | {s['chViolations'] - level['violations']} | {level['alone']} |")
    out += [
        "", f"ch-arch blocked {s['chBlocked']} of the {s['violations']} violations and sent {s['chViolations'] - s['chBlocked']} to review. On the {s['controls']} clean controls it blocked {s['controlBlocked']} and sent {s['controlReview']} to review. SonarQube reported a restricted cause on {', '.join(str(s['levels'][n]['controls']) for n in names)} of them, in the order of the table.", "",
        "## Why the line alone is not enough", "",
        "| SonarQube profile | SonarQube findings | Imported .NET build messages | ch-arch findings that share a line | Share the line and the cause |",
        "|---|---:|---:|---:|---:|",
    ]
    for name, (profile, _) in names.items():
        level = s["levels"][name]
        out.append(f"| {profile} | {level['issues']} | {level['dotnet']} | {level['sameLine']} of {s['ch']} | {level['sameCause']} |")
    out += ["", "Rules with the same cause, all rules active: " + ", ".join(f"{r} ({n})" for r, n in sorted(s["rules"].items())) + ".", "",
            "## Bringing ch-arch findings into SonarQube", "",
            "| Setup | Build | Analysis | ch-arch findings stored | With file and line | Stored twice | SonarQube findings unchanged |",
            "|---|---|---|---:|---:|---:|---|",
            f"| Package installed, normal build | {s['package']['build']} | {s['package']['analysis']} | 0 | 0 | 0 | no analysis |"]
    for name, title in (("advisory", "Package installed, findings lowered to information"), ("report", "SARIF report only"), ("twice", "Both")):
        run, kept = evidence["runs"][name], s["imports"][name]
        out.append(f"| {title} | {run['build']} | {run['analysis']} | {kept['imported']} | {kept['located']} | {kept['repeated']} | {'yes' if kept['nativeKept'] else 'no'} |")
    uploaded = {r["gate"] for r in evidence["runs"].values() if r["analysis"] == "uploaded"}
    out += ["", f"ch-arch itself reported {s['ch']} findings. The default Quality Gate returned {', '.join(sorted(uploaded))} for every uploaded analysis, including those that hold blocking ch-arch findings.", ""]
    return "\n".join(out)


def main():
    text = report(json.loads((HERE / "results/evidence.json").read_text()))
    path = HERE / "results/outcomes.md"
    if "--write" in sys.argv[1:]:
        path.write_text(text)
        print(text)
    elif path.read_text() != text:
        raise SystemExit("Results changed")
    else:
        print("The saved evidence gives the recorded results")


if __name__ == "__main__":
    main()
