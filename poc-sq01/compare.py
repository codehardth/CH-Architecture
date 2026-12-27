"""Replay a sanitized issue snapshot against the actual fixture inventory."""

import argparse
from collections import Counter, defaultdict
import csv
import hashlib
import io
import json
from pathlib import Path

import yaml

from prepare import ROOT, SCAN, WORK, source


def classify(case, rule, mapping):
    if rule.startswith("external_roslyn:CS"):
        return "compiler"
    if rule not in mapping:
        raise ValueError("Review the rule before scoring: " + rule)
    if mapping[rule] == "related":
        # This one oracle asks specifically about the declaration of writable shared state.
        if case == "01/State" and rule == "csharpsquid:S2223":
            return "direct"
        return "related"
    return "other"


def csv_text(rows):
    stream = io.StringIO()
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerows(rows)
    return stream.getvalue()


def comparison(manifest, native, policy):
    indexed = set(native["files"])
    assert len(indexed) == len(native["files"])
    owners = {}
    for key, item in manifest.items():
        for path, digest in zip(item["files"], item["hashes"], strict=True):
            assert path not in owners
            assert (
                hashlib.sha256((SCAN / path).read_bytes()).hexdigest() == digest
            ), path
            owners[path] = key
    by_case = defaultdict(list)
    counts = Counter()
    for file, line, rule, message in native["issues"]:
        case = owners.get(file)
        finding = classify(case, rule, policy)
        if file not in indexed or not message:
            raise ValueError("Unmapped file or empty diagnostic")
        counts[finding if case else "support"] += 1
        if case:
            by_case[case].append((finding, rule))

    matrix = [
        [
            "case",
            "label",
            "reference",
            "coverage",
            "direct",
            "related",
            "other",
            "compiler",
            "source_sha256",
        ]
    ]
    metrics = defaultdict(Counter)
    for key, row in sorted(manifest.items()):
        coverage = "indexed" if set(row["files"]) <= indexed else "missing"
        grouped = [
            sorted({r for kind, r in by_case[key] if kind == category})
            for category in ("direct", "related", "other", "compiler")
        ]
        matrix.append(
            [
                key,
                row["truth"],
                row["ch"],
                coverage,
                *[" ".join(g) for g in grouped],
                " ".join(row["hashes"]),
            ]
        )
        for group in (key.split("/")[0], "total"):
            m = metrics[group]
            m["cases"] += 1
            m[coverage] += 1
            if coverage == "missing":
                continue
            m["any"] += int(any(grouped[:3]))
            m["direct"] += int(bool(grouped[0]))
            m["related"] += int(bool(grouped[1]))
            m["compiler"] += int(bool(grouped[3]))
            label = row["truth"]
            if label in ("opaque", "policy", "review"):
                m["excluded"] += 1
                continue
            assert label in ("effect", "block", "pure", "pass") and row["ch"] in (
                "block",
                "pass",
                "review",
            )
            positive = label in ("effect", "block")
            m["positive" if positive else "negative"] += 1
            if row["ch"] == "review":
                m["review+" if positive else "review-"] += 1
            elif row["ch"] == "block":
                m["TP" if positive else "FP"] += 1
            else:
                m["FN" if positive else "TN"] += 1
            if grouped[0]:
                m["nativeTP" if positive else "nativeFP"] += 1
    return matrix, metrics, counts


def unpaired():
    excluded = [["case", "reason"]]
    for stage, file, keys, reason in [
        ("02", "evidence", [], "declared model vs assembly"),
        ("04", "evidence", ["cases"], "policy and build orchestration"),
        ("05", "traces", ["default", "entries"], "cross-assembly visibility"),
        ("09", "evidence", ["rows"], "two-version REST compatibility"),
    ]:
        data = json.loads(source(stage, "results/" + file + ".json"))
        for k in keys:
            data = data[k]
        excluded.extend([[stage + "/" + k, reason] for k in sorted(data)])
    return excluded


def report(native, metrics, counts, excluded):
    m = metrics["total"]
    cs, ts = (native["profiles"][lang] for lang in ("cs", "ts"))
    n = len(native["issues"])
    lines = [
        "# POC-SQ01 · Native Community Build findings",
        "",
        "[Protocol](../README.md) · [Case matrix](matrix.csv) · [Issue snapshot](native.json) · [Unpaired](unpaired.csv)",
        "",
        f"Community Build {native['server']}. {cs[0]} C# ({cs[1]} active rules) and {ts[0]} TypeScript ({ts[1]}).",
        "",
        f"{m['indexed']} of {m['cases']} staged cases indexed. {len(excluded)-1} scenarios require a different unit of analysis.",
        "",
        f"Of {n} issues, {n-counts['compiler']} came from native rules and {counts['compiler']} from Roslyn. Native issue counts by scope: {counts['direct']} direct, {counts['related']} related, {counts['other']} other and {counts['support']} on support files.",
        "",
        "## Cases with at least one finding",
        "",
        "Columns overlap. Any counts native rules only. A missing file never counts as a pass.",
        "",
        "| POC | Staged | Missing | Any | Direct | Related | Compiler |",
        "|---|---:|---:|---:|---:|---:|---:|",
    ]

    def table(columns):
        for stage in sorted(metrics):
            lines.append(
                "| "
                + " | ".join([stage] + [str(metrics[stage][k]) for k in columns])
                + " |"
            )

    table(["cases", "missing", "any", "direct", "related", "compiler"])
    lines.extend(
        [
            "",
            "## Binary expectations and reference decisions",
            "",
            "Only indexed cases with a binary oracle enter this table. Reviews remain separate for expected violations (+) and controls (−). The last two columns count exact native matches. A missing native equivalent is a coverage gap, so no native pass or false-negative rate is inferred.",
            "",
            "| POC | Violations | Controls | Ref TP | Ref FN | Ref FP | Ref TN | Review + | Review − | Native TP | Native FP |",
            "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|",
        ]
    )
    table(
        [
            "positive",
            "negative",
            "TP",
            "FN",
            "FP",
            "TN",
            "review+",
            "review-",
            "nativeTP",
            "nativeFP",
        ]
    )
    lines.extend(
        [
            "",
            f"Excluded {m['excluded']} indexed review, opaque or policy-only labels from the binary comparison. Reference decisions use the published outputs of each experiment. See the protocol for mappings and limitations.",
            "",
        ]
    )
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--live",
        action="store_true",
        help="Compare a newly collected analysis with committed evidence",
    )
    parser.add_argument(
        "--write",
        action="store_true",
        help="Refresh reviewed results from a live analysis",
    )
    args = parser.parse_args()
    results = ROOT / "results"
    manifest = json.loads((WORK / "manifest.json").read_text())
    snapshot = (
        (WORK if args.live or args.write else results) / "native.json"
    ).read_text()
    native = json.loads(snapshot)
    mapping = yaml.safe_load((ROOT / "rules.yaml").read_text())
    matrix, metrics, counts = comparison(manifest, native, mapping)
    excluded = unpaired()
    assert len(matrix) == 302 and len(excluded) == 113
    assert [r[0] for r in matrix if r[3] == "missing"] == [
        "01/Generated"
    ], "Review index coverage"
    outputs = {
        "matrix.csv": csv_text(matrix),
        "outcomes.md": report(native, metrics, counts, excluded),
        "unpaired.csv": csv_text(excluded),
        "native.json": snapshot,
    }
    for file, data in outputs.items():
        if args.write:
            (results / file).write_text(data)
        elif data != (results / file).read_text():
            raise ValueError("Evidence drift in " + file)
    print("Verified", len(manifest), "cases and", len(native["issues"]), "issues")


if __name__ == "__main__":
    main()
