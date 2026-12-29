"""Evaluate a trusted .sln in an isolated checkout. All manifests and logs are private."""
import argparse
from collections import Counter
import json
import os
from pathlib import Path
import subprocess


def run(args, directory, log, timeout=600):
    process = subprocess.run(["dotnet", *args], cwd=directory, capture_output=True, timeout=timeout,
                             env={**os.environ, "DOTNET_CLI_UI_LANGUAGE": "en", "DOTNET_NOLOGO": "1"})
    log.write_bytes(process.stderr + (process.stdout if process.returncode else b""))
    return process.returncode, process.stdout.decode("utf-8-sig", "replace")


def evaluate(project, folder, build):
    cmd = ["msbuild", project, "-nologo", "-m:1", "-p:Configuration=Release",
           "-getItem:Compile,ProjectReference,ReferencePath,Using",
           "-getProperty:AssemblyName,DefineConstants,OutputType,ProjectAssetsFile,CompilerGeneratedFilesOutputPath"]
    if build:
        cmd += ["-t:Build", "-p:BuildProjectReferences=false", "-p:EmitCompilerGeneratedFiles=true"]
    code, output = run(cmd, project.parent, folder / (project.stem + (".build" if build else ".eval")))
    if code:
        return None
    return json.loads(output)


def capture(solution, folder, layer_map=None):
    solution = solution.resolve()
    root = solution.parent
    folder.mkdir(parents=True, exist_ok=False)
    code, listing = run(["sln", solution, "list"], root, folder / "list.log")
    if code:
        raise ValueError("solution inventory unavailable")
    projects = [(root / line.strip().replace("\\", "/")).resolve() for line in listing.splitlines()
                if line.strip().endswith(".csproj")]
    if not projects or len({p.stem for p in projects}) != len(projects) or any(
            not p.is_relative_to(root) or not p.is_file() for p in projects):
        raise ValueError("expected unique C# projects in the solution directory")
    layers = ({p.stem: p.stem for p in projects} if layer_map is None
              else json.loads(layer_map.read_bytes()))
    if (not isinstance(layers, dict) or set(layers) != {p.stem for p in projects}
            or not all(isinstance(label, str) and label.strip() for label in layers.values())):
        raise ValueError("layer map must cover the inventory exactly with nonempty labels")
    rc, _ = run(["restore", solution, "-m:1", "-p:Configuration=Release"], root, folder / "restore.log", 1200)
    inputs = {p: evaluate(p, folder, False) for p in projects}
    rows = {}
    visiting = set()

    def read(p):
        if p in rows:
            return
        if p in visiting:
            raise ValueError("cyclic project graph")
        visiting.add(p)
        data = inputs[p]
        row = dict(name=p.stem, layer=layers[p.stem], evaluated=bool(data),
                   restore="unknown", build=False, references=[], files=[], binaries=[], defines="",
                   imports=[], output="Library", codes=[])
        if data:
            refs = list(dict.fromkeys(Path(i["FullPath"]).resolve() for i in data["Items"]["ProjectReference"]
                                      if i.get("ReferenceOutputAssembly", "").lower() != "false"))
            for target in refs:
                if target in inputs:
                    read(target)
            props = data["Properties"]
            row.update(name=props["AssemblyName"], output=props["OutputType"], defines=props["DefineConstants"],
                       # Keep an out-of-solution edge distinct from a project with the same filename.
                       references=[rows[t]["name"] if t in rows else str(t) for t in refs])
            asset = p.parent / props["ProjectAssetsFile"].replace(chr(92), "/")
            if asset.is_file():
                logs = json.loads(asset.read_bytes()).get("logs", [])
                row["codes"] = sorted({e["code"] for e in logs if e["level"].lower() == "error"})
                row["restore"] = "failed" if row["codes"] else "ok"
            result = evaluate(p, folder, True) if row["restore"] == "ok" else None
            row["build"] = bool(result)
            # GenerateTargetFrameworkMonikerAttribute and SDK targets add framework
            # symbols during the build. The evaluation-only property misses those symbols.
            row["defines"] = (result or data)["Properties"]["DefineConstants"]
            items = (result or data)["Items"]
            paths = [Path(i["FullPath"]) for i in items["Compile"]]
            if result:
                row["binaries"] = [i["FullPath"] for i in items["ReferencePath"]
                                   if i.get("ReferenceSourceTarget") != "ProjectReference"]
                generated = result["Properties"]["CompilerGeneratedFilesOutputPath"]
                if generated:
                    paths.extend((p.parent / generated.replace(chr(92), "/")).rglob("*.cs"))
            else:
                row["imports"] = [i["Identity"] for i in items["Using"] if not i.get("Alias")]
            row["files"] = sorted({str(f.resolve()) for f in paths if f.is_file()})
            if not row["files"]:
                row["build"] = False
        visiting.remove(p)
        rows[p] = row

    for project in projects:
        read(project)
    if len({row["name"] for row in rows.values()}) != len(rows):
        raise ValueError("ambiguous assembly identity")
    manifest = dict(root=str(root), solutionRestore=rc, projects=list(rows.values()))
    (folder / "manifest.json").write_text(json.dumps(manifest))
    print("inventory", len(rows), "restore exit", rc, "project restores",
          dict(Counter(r["restore"] for r in rows.values())), "built", sum(r["build"] for r in rows.values()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("solution", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--layers", type=Path)
    args = parser.parse_args()
    capture(args.solution, args.output.resolve(), args.layers)
