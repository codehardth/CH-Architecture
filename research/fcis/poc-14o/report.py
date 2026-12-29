"""Compute per-layer totals locally. Named artifacts and syntax witnesses stay private."""
import argparse
from collections import Counter, defaultdict
from hashlib import sha256
import json
from pathlib import Path
from zipfile import ZipFile


def summarize(manifest_path, report, archive=None, evidence=None):
    raw = manifest_path.read_bytes()
    if report.get("manifestSha256") != sha256(raw).hexdigest():
        raise ValueError("report does not match this manifest")
    manifest = json.loads(raw)
    if bool(archive) != bool(evidence):
        raise ValueError("supply both original archives")
    original_files = set()
    syntax = defaultdict(Counter)
    labels = defaultdict(Counter)
    root = Path(manifest["root"])
    project_layer = {p["name"]: p["layer"] for p in manifest["projects"]}
    rows = {p["name"]: p for p in report["coverage"]}
    if (not rows or len(rows) != len(report["coverage"]) or len(project_layer) != len(manifest["projects"])
            or set(rows) != set(project_layer)):
        raise ValueError("inventory drift")
    for project in manifest["projects"]:
        row = rows[project["name"]]
        if any(project[k] != row[k] for k in ("layer", "evaluated", "restore", "build", "references", "codes")):
            raise ValueError("capture and probe disagree")
        files = project["files"]
        if (len(files) != row["files"] or len(set(files)) != len(files)
                or row.get("sourceHashes") != [sha256(Path(f).read_bytes()).hexdigest() for f in files]):
            raise ValueError("file coverage changed")
    complete = manifest["solutionRestore"] == 0 and all(
        p["evaluated"] and p["build"] and p["restore"] == "ok" and p["errors"] == 0
        and p["files"] > 0 and set(p["references"]) <= rows.keys() for p in rows.values())
    if complete != report["complete"]:
        raise ValueError("invalid coverage status")
    if archive:
        with ZipFile(evidence) as ref, ZipFile(archive) as original:
            summary = json.loads(ref.read("out/summary.json"))
            if sha256(archive.read_bytes()).hexdigest() != summary["sha256"]:
                raise ValueError("archive drift")
            # Archive rows include shared source directories. Project filenames and assembly
            # identities can differ. Bind clues by the evaluated Compile items themselves.
            projects = {Path(f).stem for f in original.namelist() if f.endswith(".csproj")}
            if len(projects) != len(rows) or not projects <= {p["project"] for p in summary["projects"]}:
                raise ValueError("project set changed")
            compiled = defaultdict(set)
            for project in manifest["projects"]:
                for file in project["files"]:
                    compiled[Path(file).resolve()].add(project["layer"])
            for path in original.namelist():
                if path.endswith((".cs", ".csproj", ".props", ".targets", ".sln")):
                    local = root.parent / path
                    if not local.resolve().is_relative_to(root) or local.read_bytes() != original.read(path):
                        raise ValueError("source drift")
                    if path.endswith(".cs"):
                        original_files.add(local.relative_to(root).as_posix())
                        if local.resolve() not in compiled:
                            raise ValueError("missing original C# file")
            for hit in json.loads(ref.read("out/syntax.json"))["hits"]:
                path = Path(hit["file"]).relative_to(root.name)
                if hit["kind"] in ("clock", "id"):
                    layers = compiled[(root / path).resolve()]
                    if not layers:
                        raise ValueError("unmapped syntax input")
                    for owner in layers:
                        syntax[owner][path.as_posix(), hit["line"], hit["kind"]] += 1
            for hit in json.loads(ref.read("out/domain.json"))["diagnostics"]:
                if hit["id"] != "FC012":
                    continue
                path = Path(hit["file"]).relative_to(root.name)
                for prefix, kind in [("System.DateTime", "clock"), ("System.Guid.", "id")]:
                    if hit["message"].startswith("Restricted API: " + prefix):
                        owner, = compiled[(root / path).resolve()]
                        labels[owner][path.as_posix(), hit["line"], hit["column"], kind] += 1
        if sum(c.total() for c in labels.values()) != 10:
            raise ValueError("expected ten archived Domain clock and ID findings")
    totals = {}
    for layer in sorted(set(project_layer.values())):
        group = [p for p in rows.values() if p["layer"] == layer]
        observed = Counter()
        exact = Counter()
        for p in group:
            files = Counter()
            positions = Counter()
            for e in p["effects"]:
                site, kind = e["site"], e["target"]
                if kind not in ("clock", "id"):
                    continue
                files[site["file"], site["line"], kind] += 1
                positions[site["file"], site["line"], site["column"], kind] += 1
            # Linked source can appear in multiple compilations within the same layer.
            observed |= files
            exact |= positions
        checked = labels[layer]
        totals[layer] = dict(
            projects=len(group), evaluated=sum(p["evaluated"] for p in group),
            restoreFailures=sum(p["restore"] == "failed" for p in group),
            restoreUnknown=sum(p["restore"] == "unknown" for p in group),
            built=sum(p["build"] for p in group), rebound=sum(p["build"] and not p["errors"] for p in group),
            bindingErrors=sum(p["errors"] for p in group), unboundInvocations=sum(p["unbound"] for p in group),
            codes=sorted({code for p in group for code in p["codes"]}),
            references=sum(len(p["references"]) for p in group),
            missingReferences=sum(len(set(p["references"]) - rows.keys()) for p in group),
            directTypeUse=sum(len(set(p["typeUse"]) & set(p["references"])) for p in group),
            directCalled=sum(len(set(p["called"]) & set(p["references"])) for p in group),
            indirectCalled=sum(len(set(p["called"]) - set(p["references"])) for p in group),
            noObservedUse=sum(len((set(p["references"]) & rows.keys()) - set(p["typeUse"]) - set(p["called"]))
                              for p in group),
            crossCalls=sum(len(p["crossCalls"]) for p in group),
            effectPaths=sum(project_layer[path["source"].split("/")[0]] == layer for path in report["paths"]),
            clockOrId=observed.total(),
            originalClockOrId=sum(n for (f, _, _), n in observed.items() if f in original_files) if archive else None,
            syntaxClues=syntax[layer].total() if archive else None,
            unmatchedClues=(syntax[layer] - observed).total() if archive else None,
            labeled=checked.total(), missed=(checked - exact).total() if checked else None)
    return dict(complete=report["complete"], solutionRestore=manifest["solutionRestore"],
                originalFiles=len(original_files) if archive else None, layers=totals)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("manifest", "report"):
        parser.add_argument(arg, type=Path)
    parser.add_argument("--archive", type=Path)
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()
    print(json.dumps(summarize(args.manifest, json.loads(args.report.read_bytes()),
                               args.archive, args.evidence), indent=2))
