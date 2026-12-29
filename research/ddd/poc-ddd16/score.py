"""Compare one detector report with labels kept in a separate file. Print aggregate counts only."""
import argparse
from collections import Counter
import json
from pathlib import Path

ROLES = {"root", "child", "neither", "unknown"}
OUTCOMES = ("correct", "falsePositive", "miss", "unresolved", "trueNegative", "unlabeled")


def tally(outcomes):
    counts = Counter(outcomes)
    return {name: counts[name] for name in OUTCOMES}


def check(labels):
    types = labels["types"]
    for name, row in types.items():
        if row["role"] not in ROLES or ("owner" in row) != (row["role"] == "child"):
            raise ValueError(f"a child needs an owner and other roles must omit it: {name}")
        if row["role"] == "child" and row["owner"] not in types:
            raise ValueError(f"unlabeled owner of {name}")
    if not labels.get("source"):
        raise ValueError("record where the labels came from")


def score(report, labels):
    check(labels)
    types, spaces = labels["types"], labels["contexts"]
    concrete = {e["type"] for e in report["entities"]}
    if missing := set(types) - concrete:
        raise ValueError(f"{len(missing)} labeled types are absent from the report")

    def roots(predicted):
        for name, row in types.items():
            if row["role"] == "unknown":
                yield "unlabeled"
            elif name in predicted:
                yield "correct" if row["role"] == "root" else "falsePositive"
            else:
                yield "miss" if row["role"] == "root" else "trueNegative"

    # The runner accepts a reviewed boundary only for an owner that discovery proposes as a root.
    known = {r["type"] for r in report["rootReviews"] if r["status"] != "Uncertain"}
    approved = []

    def ownership():
        """One outcome per stored child. A child with no supported collection counts as a miss."""
        seen = set()
        for edge in report["ownership"]:
            link = edge["link"]
            row = types.get(link["child"], {"role": "unknown"})
            seen.add(link["child"])
            owned = row.get("owner") == link["owner"]
            if row["role"] == "unknown":
                yield "unlabeled"
            elif edge["role"] == "Child":
                if owned and link["owner"] in known:
                    approved.append(link)
                yield "correct" if owned else "falsePositive"
            else:
                yield "unresolved" if owned else "miss" if row["role"] == "child" else "trueNegative"
        yield from ("miss" for name, row in types.items() if row["role"] == "child" and name not in seen)

    def contexts():
        for row in report["contexts"]:
            space = max((s for s in spaces if row["type"].startswith(s + ".")), key=len, default=None)
            if space is None:
                yield "unlabeled"
            elif row["status"] != "candidate":
                yield "unresolved"
            else:
                yield "correct" if row["candidate"] == spaces[space] else "falsePositive"

    rows = report["rootReviews"]
    result = {
        "contexts": tally(contexts()),
        "rootMarkers": tally(roots({r["type"] for r in rows if r["status"] in ("Candidate", "Declared")})),
        "rootLifecycle": tally(roots({a["type"] for a in report["aggregates"] if a["status"] == "root-candidate"})),
        "ownership": tally(ownership()),
        "writes": dict(sorted(Counter(b["decision"] for b in report["boundaries"]
                                      if b["site"]["kind"] != "reference").items())),
    }
    model = {"reviewedBy": labels["source"], "boundaries": approved, "forbiddenReferences": [], "mappings": []}
    return result, model


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("labels", type=Path)
    parser.add_argument("--model", type=Path, help="write the confirmed ownership edges for a second run")
    args = parser.parse_args()
    counts, reviewed = score(json.loads(args.report.read_bytes()), json.loads(args.labels.read_bytes()))
    if args.model:
        args.model.write_text(json.dumps(reviewed, indent=2) + "\n")
    print(json.dumps(counts, indent=2))
