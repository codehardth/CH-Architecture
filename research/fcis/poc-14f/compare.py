"""Join research previews to a completed private 14H replay. Emit totals only."""
import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import subprocess

DLL = Path(__file__).resolve().parents[2] / "ddd/poc-ddd01/bin/Release/net10.0/Discovery.dll"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def key(row):
    return row["file"], row["line"], row["column"]


def compare(data, report):
    rows = report["diagnostics"]
    require(report.get("status") == "block" and report.get("exit") == 1 and
            report.get("covered") == ["FC012", "FC012U", "AR004"] and
            "summary" not in report and not any("count" in r for r in rows), "incomplete 14H evidence")
    writes = Counter(key(d) for d in rows if d["id"] == "FC012M" or
                     d["id"] == "FC012" and d["message"].startswith("Non-local write (strict policy):"))
    mutations = data["mutations"]
    require(writes == Counter(key(m["write"]) for m in mutations) and
            sum(writes.values()) == 566 and max(writes.values()) == 1, "unmatched or duplicate write")
    reviewed = Counter(key(d) for d in rows if d["id"] == "FC012M")
    proposed = Counter(key(m["write"]) for m in mutations if m["proposed"] == "FC012M")
    require(reviewed <= proposed, "existing self-write review lost")
    approved = set(data["approvedTypes"])
    added = proposed - reviewed
    for m in mutations:
        w = m["write"]
        require(m["strict"] == "FC012" and m["proposed"] in ("FC012", "FC012M"), "invalid preview")
        if key(w) in added:
            require(m["approved"] and w["receiver"] in approved and w["inherited"] and
                    w["declaringType"] != w["receiver"] and w["storage"] in ("field", "auto-property"),
                    "unproven change")
    candidates = {e["type"] for e in data["entities"] if e["classification"] == "EntityCandidate"}
    return dict(approved=len(approved), matched=len(approved & candidates), additional=len(candidates - approved),
                writes=sum(writes.values()), installedReviews=sum(reviewed.values()), proposedReviews=sum(proposed.values()),
                inheritedDelta=sum(added.values()), installedErrors=sum(r["id"] == "FC012" for r in rows),
                projectedErrors=sum(r["id"] == "FC012" for r in rows) - sum(added.values()))


def run(source, reference, replay):
    metrics = json.loads((replay / "metrics.json").read_bytes())
    require(metrics["complete"] is True, "incomplete run")
    pins = metrics["freeze"]["inputs"]
    for path in source.rglob("*"):
        if path.is_file() and not {"bin", "obj"}.intersection(path.relative_to(source).parts):
            # The original consumer adds exactly one private analyzer reference. Bind the
            # uninstrumented SDK project only if reproducing that insertion gives the pinned hash.
            content = path.read_bytes()
            if path.suffix == ".csproj":
                version = metrics["freeze"]["product"]["version"]
                insertion = ('  <ItemGroup>\n    <PackageReference Include="CH.Architecture.Purity" '
                             f'Version="[{version}]" PrivateAssets="all" />\n  </ItemGroup>\n</Project>')
                content = path.read_text().replace("</Project>", insertion).encode()
            require(sha256(content).hexdigest() == pins.get(path.relative_to(source).as_posix()),
                    "source drift")
    require(sum(1 for p in source.rglob("*.cs") if not {"bin", "obj"}.intersection(p.relative_to(source).parts)) == 160,
            "missing source")
    summary = {"profiles": {}}
    for profile in ("strict", "pragmatic", "pragmatic-plus"):
        path = reference / (profile + ".yaml")
        require(sha256(path.read_bytes()).hexdigest() == pins[path.name], "policy drift")
        raw = subprocess.run(["dotnet", DLL, source, "--policy", path], check=True,
                             timeout=180, capture_output=True)
        data = json.loads(raw.stdout)
        require(data["mode"] == "review-only" and not data["unresolvedApprovals"], "unresolved policy")
        report = json.loads((replay / (profile + ".json")).read_bytes())
        require(Counter(d["id"] for d in report["diagnostics"]) == metrics["profiles"][profile]["counts"],
                "report drift")
        summary["profiles"][profile] = compare(data, report)
        if profile == "strict":
            require(not data["approvedTypes"], "strict approved types")
            entities = data["entities"]
            summary["classification"] = Counter(e["classification"] for e in entities)
            summary["rootStatus"] = Counter(e["rootStatus"] for e in entities)
        else:
            require(data["entities"] == entities, "discovery changed with purity profile")
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("source", "reference", "replay"):
        parser.add_argument(arg, type=Path)
    print(json.dumps(run(**vars(parser.parse_args())), indent=2, sort_keys=True))
