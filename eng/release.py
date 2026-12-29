"""Build a matched NuGet pair from product sources and verify a downloaded release."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
PRODUCT = ROOT / "src/product"
PREFIX = ET.parse(PRODUCT / "Directory.Build.props").findtext(".//VersionPrefix")
CLI = "CH.Architecture"
ANALYZER = CLI + ".Purity"
TOOL = "tools/net10.0/any/"
SCHEMA = "schemas/architecture.v1.schema.json"
ASSETS = {
    CLI: {TOOL + name for name in ("CH.Architecture.dll", "CH.Architecture.Core.dll",
                                    "YamlDotNet.dll", "Microsoft.VisualStudio.SolutionPersistence.dll", "DotnetToolSettings.xml",
                                    "discovery/CH.Architecture.Discovery.dll", "discovery/Discovery.targets",
                                    "adoption/CH.Architecture.Purity.dll", "adoption/CH.Architecture.Purity.targets",
                                    "adoption/Adoption.targets", SCHEMA)},
    ANALYZER: {"analyzers/dotnet/cs/CH.Architecture.Purity.dll", "build/CH.Architecture.Purity.targets"},
}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def version(tag, build):
    if tag is not None:
        require(re.fullmatch(r"v" + re.escape(PREFIX) + r"(?:-preview\.[1-9][0-9]*)?", tag),
                f"Expected v{PREFIX} or v{PREFIX}-preview.N")
        return tag[1:]
    if build is None:
        return PREFIX + "-preview.0"
    require(re.fullmatch(r"[1-9][0-9]*\.[1-9][0-9]*", build), "Expected RUN_ID.ATTEMPT")
    return PREFIX + "-ci." + build


def inspect(feed, release):
    files = {f"{name}.{release}.nupkg": name for name in ASSETS}
    require({p.name for p in feed.glob("*.nupkg")} == set(files), "Unexpected or missing NuGet package")
    hashes = {}
    for file, name in files.items():
        path = feed / file
        with ZipFile(path) as package:
            paths = package.namelist()
            require(len(paths) == len(set(paths)) and ASSETS[name] <= set(paths), f"Invalid assets in {file}")
            meta = ET.fromstring(package.read(name + ".nuspec")).find("{*}metadata")
            require(meta.findtext("{*}id") == name and meta.findtext("{*}version") == release,
                    f"Package identity mismatch in {file}")
            if name == ANALYZER:
                require(not any(p.startswith("lib/") for p in paths), "Analyzer leaked a runtime dependency")
            else:
                require([p for p in paths if p.endswith(".schema.json")] == [TOOL + SCHEMA], "Extra policy schema")
                require(package.read(TOOL + SCHEMA) == (PRODUCT / SCHEMA).read_bytes(), "Policy schema mismatch")
                settings = ET.fromstring(package.read(TOOL + "DotnetToolSettings.xml"))
                command = settings.find(".//Command")
                require(command.get("Name") == "ch-arch" and command.get("EntryPoint") == CLI + ".dll",
                        "Unexpected tool command")
        hashes[file] = hashlib.sha256(path.read_bytes()).hexdigest()
    # The no-install adoption scan must load the very same analyzer and targets as a configured project.
    with ZipFile(feed / f"{CLI}.{release}.nupkg") as tool, ZipFile(feed / f"{ANALYZER}.{release}.nupkg") as analyzer:
        for asset in ASSETS[ANALYZER]:
            require(tool.read(TOOL + "adoption/" + Path(asset).name) == analyzer.read(asset),
                    f"Bundled analyzer mismatch in {asset}")
    return hashes


def verify(feed, commit, tag=None):
    doc = json.loads((feed / "manifest.json").read_text())
    require(doc["commit"] == commit, "Artifact came from another commit")
    if tag is not None:
        require(doc["version"] == version(tag, None), "Tag and package versions differ")
    require(doc["sha256"] == inspect(feed, doc["version"]), "Package checksum mismatch")
    return doc["version"]


def pack(destination, release, commit):
    # A clean build with no POC checkout, .git directory, inherited props or stale binaries.
    with TemporaryDirectory(prefix="ch-product-") as tmp:
        root = Path(tmp)
        source = root / "src/product"
        shutil.copytree(PRODUCT, source, ignore=shutil.ignore_patterns("bin", "obj"))
        shared = root / "src/CH.Purity"
        shared.mkdir()
        for file in (ROOT / "src/CH.Purity").glob("*.cs"):
            shutil.copy2(file, shared)
        feed = root / "feed"
        sdks = {}
        for folder, expected in (("Purity", r"10\.0\.1[0-9]{2}"), ("Discovery", r"10\.0\.1[0-9]{2}"),
                                 ("Cli", r"11\.0\.101")):
            cwd = source / folder
            sdk = subprocess.check_output(["dotnet", "--version"], cwd=cwd, text=True).strip()
            require(re.fullmatch(expected, sdk), f"Unexpected {folder} SDK {sdk}")
            sdks[folder] = sdk
            props = [f"-p:Version={release}", f"-p:RepositoryCommit={commit}"]
            subprocess.run(["dotnet", "restore", "--locked-mode", *props], cwd=cwd, check=True)
            if folder == "Discovery":
                subprocess.run(["dotnet", "build", "-c", "Release", "--no-restore", *props], cwd=cwd, check=True)
                continue
            subprocess.run(["dotnet", "pack", "-c", "Release", "--no-restore", "-o", feed, *props],
                           cwd=cwd, check=True)
        manifest = dict(version=release, commit=commit, sdks=sdks, sha256=inspect(feed, release))
        (feed / "manifest.json").write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n")
        # Confirm that the product's own Core enforces FC012. Only mutate the disposable copy.
        (source / "Core/ClockProbe.cs").write_text(
            "internal class ClockProbe { public static int Day => System.DateTime.UtcNow.Day; }\n")
        probe = subprocess.run(["dotnet", "build", "--no-restore", "-c", "Release", *props],
                               cwd=source / "Core", capture_output=True, text=True)
        require(probe.returncode == 1 and re.search(r"ClockProbe\.cs\(1,\d+\): error FC012:", probe.stdout),
                "Core did not block the injected clock read\n" + probe.stdout[-1200:])
        destination.mkdir(parents=True, exist_ok=True)
        require(not any(destination.iterdir()), f"Use an empty output directory: {destination}")
        for file in feed.iterdir():
            shutil.copy2(file, destination / file.name)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("action", choices=("pack", "verify"))
    parser.add_argument("feed", type=Path)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--tag")
    source.add_argument("--build")
    args = parser.parse_args()
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if args.action == "pack":
        pack(args.feed, version(args.tag, args.build), commit)
    release = verify(args.feed, commit, args.tag)
    if args.build:
        require(release == version(None, args.build), "Unexpected CI version")
    print(f"Verified {release} at {commit}", flush=True)


if __name__ == "__main__":
    main()
