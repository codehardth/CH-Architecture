"""Validate the graph, replay the historical fixtures and generate reproducible evidence."""

import argparse
from collections import Counter
import csv
import io
import json
import tempfile
from pathlib import Path

from replay import replay
from scan import ROOT, SDK, Graph, capture, encode, index, load, parse, prepare, sarif


def require(ok, detail):
    if not ok:
        raise ValueError(detail)


def check_trace(result, expected, raw):
    records = result["entries"]
    require(set(records) == set(expected), "Unexpected entry set")
    for name, (direct, status, *terminal) in expected.items():
        row = records[name]
        require((row["entryOnly"], row["status"]) == (direct, status), f"{name}: {row}")
        if terminal:
            first = row["issues"][0]
            require(
                terminal[0] in first["detail"] and len(first["path"]) == terminal[1],
                f"{name}: expected {terminal} got {first}",
            )
        for issue in row["issues"]:
            pos = row["entry"]
            for edge in issue["path"]:
                require(
                    edge["from"] == pos and edge in raw["calls"],
                    f"Broken chain: {name}",
                )
                pos = edge["to"]
            require(
                pos == issue["owner"] and issue["site"]["line"] > 0,
                f"Invalid terminal {name}",
            )
    require(
        {x["id"] for x in records["mixed"]["issues"]} == {"FC012", "FC012U"},
        "Lost secondary finding",
    )
    require(len(records["diamond"]["issues"]) == 1, "Duplicate terminal")
    require(
        len(records["pure-recursion"]["visited"]) == 1, "Recursion did not converge"
    )
    require(
        any(
            "Unreachable" in d["owner"] and d["id"] == "FC012" for d in raw["findings"]
        ),
        "Unused method was not analyzed",
    )
    require(
        all(
            "Unreachable" not in node
            for row in records.values()
            for node in row["visited"]
        ),
        "Uncalled method leaked into an entry",
    )
    for name, kind in [
        ("getter", "get"),
        ("operator", "binary"),
        ("constructor", "new"),
        ("conversion", "convert"),
        ("initializer", "instance-init"),
        ("static-initializer", "type-init"),
    ]:
        require(
            kind in {e["kind"] for e in records[name]["issues"][0]["path"]},
            "Missing " + kind,
        )


def compare_coverage(tree, root, config, raw, work):
    opened = index(
        tree, root, config["sources"] + config["opaque"], [], work / "all-sources"
    )
    binary = index(
        tree,
        root,
        ["Shop.Core"],
        ["Shop.Pricing", "Shop.Rules", "Shop.Vendor"],
        work / "core-only",
    )

    def analyze(graph):
        return Graph(graph).analyze(config["entries"], config["limits"])["entries"]

    base = analyze(raw)
    extended = analyze(opened)
    restricted = analyze(binary)
    changed = {n for n in base if base[n]["status"] != extended[n]["status"]}
    require(changed == {"vendor-clock", "vendor-pure"}, str(changed))
    require(
        extended["vendor-clock"]["status"] == "block"
        and "DateTime.UtcNow" in extended["vendor-clock"]["issues"][0]["detail"]
        and extended["vendor-pure"]["status"] == "pass",
        "Vendor comparison",
    )
    for key in ["floating", "fixed"]:
        require(
            restricted[key]["status"] == "review",
            "Missing assembly incorrectly trusted",
        )
    require(
        base["floating"]["status"] == "block" and base["fixed"]["status"] == "pass",
        "Source coverage pair",
    )
    return {
        name: [
            restricted[name]["status"],
            base[name]["status"],
            extended[name]["status"],
        ]
        for name in base
    }


def limits_and_binding(graph, config, work, root, tree):
    entry = config["entries"]["floating"]
    for d, m, reason in [(1, 12, "maxDepth"), (8, 1, "maxMethods")]:
        x = graph.trace(entry, d, m)
        require(
            x["status"] == "review" and reason in x["issues"][0]["detail"],
            reason + " unsafe result",
        )
    try:
        graph.trace("Shop.Core::M:Missing", 8, 32)
    except ValueError as exc:
        require("Missing entry" in str(exc), str(exc))
    else:
        raise ValueError("Missing entry accepted")
    try:
        index(tree, root, config["sources"], [], work / "missing-project")
    except RuntimeError as exc:
        require("project set differs" in str(exc), str(exc))
    else:
        raise ValueError("Missing project accepted")


def brief(key):
    return (
        key.split("::")[-1]
        .removeprefix("M:")
        .removeprefix("T:")
        .split("(")[0]
        .split("``")[0]
        .replace("Shop.", "")
    )


def build_outputs(raw, result, coverage, old, smoke):
    rows = result["entries"]
    example = sarif({"floating": rows["floating"]})
    (finding,) = example["runs"][0]["results"]
    steps = finding["codeFlows"][0]["threadFlows"][0]["locations"]
    sites = [s["location"]["physicalLocation"] for s in steps]
    require(
        finding["ruleId"] == "FC012"
        and finding["level"] == "error"
        and [(s["artifactLocation"]["uri"], s["region"]["startLine"]) for s in sites]
        == [("Core/Orders.cs", 18), ("Pricing/Price.cs", 8), ("Rules/Tax.cs", 6)],
        "Missing SARIF witness",
    )
    subset = {n: x for n, x in old.items() if x["suite"] != "unmarked"}
    require(len(subset) == 72 and len(old) == 76, "Historical case count")
    for n, x in subset.items():
        require(
            x["fileOnly11"]
            == ("pass" if x["historical"] == "silent" else x["historical"]),
            f"Baseline drift: {n}",
        )
    diffs = {
        n: (x["fileOnly11"], x["source"])
        for n, x in subset.items()
        if x["fileOnly11"] != x["source"]
    }
    require(
        diffs
        == {
            "External": ("review", "block"),
            "ExternalPure": ("review", "pass"),
            "Lazy": ("pass", "review"),
        },
        f"Unexpected change: {diffs}",
    )
    oldcsv = io.StringIO()
    writer = csv.DictWriter(
        oldcsv, fieldnames=["case", *next(iter(old.values()))], lineterminator="\n"
    )
    writer.writeheader()
    for name, x in old.items():
        writer.writerow({"case": name, **x})
    out = [
        "# POC-05 results",
        "",
        f"SDK {SDK}. All {len(rows)} entry-point expectations matched. The intentionally unsafe sample returns a blocked verdict.",
        "",
        "[Protocol](../README.md) · [Graph](graph.json) · [Call paths](traces.json) · [SARIF example](floating.sarif) · [Historical replay](replay.csv)",
        "",
        "## Same compiled project graph, different source visibility",
        "",
        "Opaque projects are reference-only for the scanner. Each column uses the exact same build.",
        "",
        "| Entry | Core only | Core + Pricing + Rules | All four |",
        "|---|---|---|---|",
    ]
    for name in ("fixed", "floating", "vendor-pure", "vendor-clock"):
        out.append("| " + " | ".join([name, *coverage[name]]) + " |")
    out += [
        "",
        "## Historical replay",
        "",
        "72 marked POC-01 cases, with four unmarked controls shown separately in the CSV. File-level results on .NET 11 agreed with the archived CH decisions after mapping silent to pass.",
        "",
        "| Group | File only B/R/P | Graph, Support opaque B/R/P | Graph, Support source B/R/P |",
        "|---|---|---|---|",
    ]
    for group in ("effect", "pure", "opaque", "policy"):
        counts = []
        for mode in ("fileOnly11", "referenceOnly", "source"):
            c = Counter(x[mode] for x in subset.values() if x["truth"] == group)
            counts.append(" / ".join(str(c[k]) for k in ["block", "review", "pass"]))
        out.append("| " + " | ".join([group, *counts]) + " |")
    out += [
        "",
        "B/R/P means block, review and pass. A pass is silence within the scanned scope.",
        "",
        "## Entry decisions",
        "",
        "Direct counts only the original diagnostics located in the entry itself. Graph adds reachable bodies and explicit uncertainty checks. The last column shows the shortest witness for the highest-severity finding. See traces.json for all terminals.",
        "",
        "| Entry | Direct | Graph | First witness |",
        "|---|---|---|---|",
    ]
    for name, r in rows.items():
        path = "—"
        if r["issues"]:
            f = r["issues"][0]
            labels = [brief(edge["from"]) for edge in f["path"]] + [brief(f["owner"])]
            detail = f["detail"].split(". Pass values")[0].split(". Inspect the")[0]
            path = "`" + " → ".join(labels) + " → " + detail + "`"
        out.append("| " + " | ".join([name, r["entryOnly"], r["status"], path]) + " |")
    out += [
        "",
        "## Other checks",
        "",
        "- Traversal depth and node limits each produced review. An absent entry point or undeclared project failed the check.",
        "- POC-04 Orders.Decide was scanned separately with the same engine. Its C# 15 union and data-only effects produced no finding in the checked scope.",
        "",
    ]
    return {
        "outcomes.md": "\n".join(out),
        "graph.json": encode(raw),
        "traces.json": encode(dict(default=result, visibility=coverage, poc04=smoke)),
        "floating.sarif": encode(example),
        "replay.csv": oldcsv.getvalue(),
    }


def run(work):
    config, root, proj = parse(ROOT / "architecture.yaml")
    prepare()
    tree = capture(proj, work / "build")
    raw = index(tree, root, config["sources"], config["opaque"], work / "index")
    graph = Graph(raw)
    result = graph.analyze(config["entries"], config["limits"])
    check_trace(result, load(ROOT / "cases.yaml"), raw)
    coverage = compare_coverage(tree, root, config, raw, work)
    limits_and_binding(graph, config, work, root, tree)
    old = replay(work / "history")
    p4, r4, proj4 = parse(ROOT / "poc04.yaml")
    cap = capture(proj4, work / "poc04-build")
    current = index(cap, r4, p4["sources"], p4["opaque"], work / "poc04")
    smoke = Graph(current).analyze(p4["entries"], p4["limits"])
    require(
        smoke["status"] == "pass" and len(smoke["entries"]["decide"]["visited"]) > 1,
        "POC-04 smoke",
    )
    return build_outputs(raw, result, coverage, old, smoke)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    base = ROOT / ".work"
    base.mkdir(exist_ok=True)
    folder = Path(tempfile.mkdtemp(dir=base, prefix="suite-"))
    print("Working directory", folder, flush=True)
    generated = run(folder)
    out = ROOT / "results"
    out.mkdir(exist_ok=True)
    for name, text in generated.items():
        if args.check:
            require(
                (out / name).read_bytes() == text.encode(), f"Changed result: {name}"
            )
        else:
            (out / name).write_bytes(text.encode())
    print(generated["outcomes.md"].splitlines()[2])
    print("Verified POC-01 replay, guard cases and POC-04 smoke.")
