"""Join research previews to a completed private 14H replay. Emit totals only."""
import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys

DLL = Path(__file__).resolve().parents[2] / "ddd/poc-ddd01/bin/Release/net10.0/Discovery.dll"
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "poc-14h"))
from replay import PROFILES, check_report, fixed, require, sites


def check_reference(report, reference):
    check_report(reference)
    protected = sites(reference, fixed)
    require(sum(protected.values()) == 682 and protected <= sites(report, fixed),
            "protected 14H finding changed")


def key(row):
    return row["file"], row["line"], row["column"]


def compare(data, report):
    check_report(report)
    rows = report["diagnostics"]
    writes = Counter(key(d) for d in rows if d["id"] == "FC012M" or
                     d["id"] == "FC012" and d["message"].startswith("Non-local write (strict policy):"))
    mutations = data["mutations"]
    require(writes == Counter(key(m["write"]) for m in mutations) and
            sum(writes.values()) == 566 and max(writes.values()) == 1, "unmatched or duplicate write")
    reviewed = Counter(key(d) for d in rows if d["id"] == "FC012M")
    receivers = {key(d): d.get("selfType") for d in rows if d["id"] == "FC012M"}
    proposed = Counter(key(m["write"]) for m in mutations if m["proposed"] == "FC012M")
    require(reviewed <= proposed, "existing self-write review lost")
    approved = set(data["approvedTypes"])
    added = proposed - reviewed
    for m in mutations:
        w = m["write"]
        require(m["strict"] == "FC012" and m["proposed"] in ("FC012", "FC012M"), "invalid preview")
        if m["proposed"] != "FC012M":
            continue
        require(m["approved"] is True and w["receiver"] in approved and
                w["storage"] in ("field", "auto-property"), "unproven self-write")
        if key(w) in added:
            require(w["inherited"] is True and w["declaringType"] != w["receiver"], "unproven change")
        else:
            require(w["inherited"] is False and w["declaringType"] == w["receiver"] and
                    receivers[key(w)] == w["receiver"].partition("/")[2], "installed receiver mismatch")
    candidates = {e["type"] for e in data["entities"] if e["classification"] == "EntityCandidate"}
    return dict(approved=len(approved), matched=len(approved & candidates), additional=len(candidates - approved),
                writes=sum(writes.values()), installedReviews=sum(reviewed.values()), proposedReviews=sum(proposed.values()),
                inheritedDelta=sum(added.values()), installedErrors=sum(r["id"] == "FC012" for r in rows),
                projectedErrors=sum(r["id"] == "FC012" for r in rows) - sum(added.values()))


def run(source, reference, replay):
    metrics = json.loads((replay / "metrics.json").read_bytes())
    require(metrics["complete"] is True, "incomplete run")
    pins = metrics["freeze"]["inputs"]
    inputs = set()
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
            name = path.relative_to(source).as_posix()
            require(sha256(content).hexdigest() == pins.get(name), "source drift")
            inputs.add(name)
    references = {f"{p}.{ext}" for p in PROFILES for ext in ("yaml", "json")}
    require(inputs == set(pins) - references and sum(p.endswith(".cs") for p in inputs) == 160,
            "missing or unexpected input")
    summary = {"profiles": {}}
    for profile in PROFILES:
        path = reference / (profile + ".yaml")
        require(sha256(path.read_bytes()).hexdigest() == pins[path.name], "policy drift")
        original = path.with_suffix(".json").read_bytes()
        require(sha256(original).hexdigest() == pins[path.with_suffix(".json").name], "reference drift")
        report = json.loads((replay / (profile + ".json")).read_bytes())
        require(Counter(d["id"] for d in report["diagnostics"]) == metrics["profiles"][profile]["counts"],
                "report drift")
        check_reference(report, json.loads(original))
        raw = subprocess.run(["dotnet", DLL, source, "--policy", path], check=True,
                             timeout=180, capture_output=True)
        data = json.loads(raw.stdout)
        require(data["mode"] == "review-only" and not data["unresolvedApprovals"], "unresolved policy")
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
