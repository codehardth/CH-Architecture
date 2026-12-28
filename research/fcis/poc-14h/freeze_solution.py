"""Freeze or verify a *local* inventory of the second sample for a later POC-14O replay."""
import argparse
from hashlib import sha256
import json
from pathlib import Path


def inventory(root, feed):
    summary = json.loads((root / "out/summary.json").read_bytes())
    files = [p for folder in ("base", "core") for p in (root / folder).rglob("*")
             if p.is_file() and not {"bin", "obj", ".git", "node_modules"}.intersection(p.relative_to(root).parts)]
    projects = sum(p.suffix == ".csproj" and p.is_relative_to(root / "base") for p in files)
    if not projects or not any(p.suffix in (".sln", ".slnx") for p in files):
        raise ValueError("missing solution inventory")
    files.extend(root / "out" / name for name in ("domain.json", "inventory.json", "layers.json", "summary.json"))
    files.extend(root / name for name in ("release.exit", "solution-build.exit"))
    packages = [feed / f"{name}.{summary['cli']}.nupkg" for name in ("CH.Architecture", "CH.Architecture.Purity")]
    return dict(source=summary["sha256"], sdk=summary["sdk"], version=summary["cli"], projects=projects,
                packages={p.name: sha256(p.read_bytes()).hexdigest() for p in packages},
                inputs={str(p.relative_to(root)): sha256(p.read_bytes()).hexdigest() for p in files},
                fullBuild=int((root / "solution-build.exit").read_text()), crossLayerReplay="untested")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("root", "feed", "manifest"):
        parser.add_argument(arg, type=Path)
    parser.add_argument("--freeze", action="store_true")
    a = parser.parse_args()
    pins = inventory(a.root, a.feed)
    if a.freeze:
        with a.manifest.open("x") as stream:
            json.dump(pins, stream, indent=2, sort_keys=True)
    elif json.loads(a.manifest.read_bytes()) != pins:
        raise ValueError("solution snapshot drift")
    print(pins["projects"], "projects pinned, original solution build exit", pins["fullBuild"])
