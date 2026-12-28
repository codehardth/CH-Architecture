"""Local-only replay of a trusted, isolated Domain snapshot. Requires psutil."""
import argparse
from collections import Counter
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
from statistics import median
import subprocess
from tempfile import TemporaryDirectory
from time import monotonic, sleep

import psutil


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def sites(report, predicate):
    return Counter((d["file"], d["line"], d["column"], d["id"], d["message"])
                   for d in report["diagnostics"] if predicate(d))


def fixed(d):
    return d["id"] in ("FC012", "FC012M")


def scan(root, env, tool):
    with TemporaryDirectory() as tmp:
        output = Path(tmp) / "report"
        start, peak = monotonic(), 0
        with output.open("wb") as stream, subprocess.Popen(
            [tool, "check", "--format", "json"], cwd=root, stdout=stream, env=env
        ) as process:
            tree = psutil.Process(process.pid)
            while process.poll() is None:
                try:
                    peak = max(peak, sum(p.memory_info().rss for p in [tree, *tree.children(recursive=True)]))
                except psutil.NoSuchProcess:
                    pass
                if monotonic() - start > 240:
                    for p in tree.children(recursive=True):
                        p.kill()
                    process.kill()
                    raise TimeoutError("scan incomplete")
                sleep(.05)
        cost = [round(monotonic() - start, 3), round(peak / 1048576, 1)]
        require(process.returncode == 1 and peak > 0, "incomplete or unexpected exit")
        report = json.loads(output.read_bytes())
        require(report["status"] == "block" and report["exit"] == 1 and
                report["schema"] == "ch.architecture/1" and "summary" not in report, "incomplete report")
        return report, cost


def run(a, work):
    original = json.loads((a.reference / "summary.json").read_bytes())
    source = work / "consumer"
    shutil.copytree(a.source, source, ignore=shutil.ignore_patterns("bin", "obj"))
    files = sorted(p for p in source.rglob("*") if p.is_file() and p.name != "architecture.yaml")
    require(sum(p.suffix == ".cs" for p in files) == original["files"] == 160, "wrong snapshot")
    pins = {str(p.relative_to(source)): digest(p) for p in files}
    profiles = ["strict", "pragmatic", "pragmatic-plus"]
    for profile in profiles:
        for ext in ["yaml", "json"]:
            path = a.reference / f"{profile}.{ext}"
            pins[path.name] = digest(path)
    sdk = original["sdk"]
    freeze = dict(snapshot=original["sha256"], sdk=sdk, product=original["product"], inputs=pins)
    baseline = json.loads(a.baseline.read_bytes()) if a.baseline else None
    require(not a.retry or baseline, "a retry requires the original benchmark")
    if baseline:
        require(baseline["freeze"] == freeze and baseline["complete"], "benchmark drift")
    (source / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
    (source / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/><add key="local" value="../feed"/></packageSources></configuration>')
    shutil.copytree(a.feed, work / "feed")
    packages = {p.name: digest(p) for p in a.feed.glob("*.nupkg")}
    cli, = [p for p in packages if p.startswith("CH.Architecture.") and ".Purity." not in p]
    version = cli.removeprefix("CH.Architecture.").removesuffix(".nupkg")
    require(f"CH.Architecture.Purity.{version}.nupkg" in packages, "missing analyzer")
    project, = source.rglob("*.csproj")
    old = original["product"]["version"]
    require(project.read_text().count(old) == 1, "wrong analyzer pin")
    project.write_text(project.read_text().replace(old, version))
    env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"), DOTNET_CLI_HOME=str(work),
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_UI_LANGUAGE="en-US",
               DOTNET_CLI_USE_MSBUILD_SERVER="0", MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false")
    require(subprocess.check_output(["dotnet", "--version"], cwd=source, env=env, text=True).strip() == sdk, "SDK drift")
    subprocess.run(["dotnet", "tool", "install", "CH.Architecture", "--version", version,
                    "--tool-path", "../tools"], cwd=source, env=env, check=True)
    result = dict(freeze=freeze, packages=packages, profiles={}, complete=False)
    for profile in ([a.retry] if a.retry else profiles):
        expected = json.loads((a.reference / f"{profile}.json").read_bytes())
        shutil.copyfile(a.reference / f"{profile}.yaml", source / "architecture.yaml")
        costs = []
        for _ in range(3):
            actual, cost = scan(source, env, work / "tools/ch-arch")
            if costs:
                require(actual == last, "unstable diagnostics")
            last = actual
            costs.append(cost)
        protected = sites(expected, fixed)
        require(sum(protected.values()) == 682 and protected <= sites(actual, fixed), "lost effect")
        restricted = [d["message"].split(": ")[1].split(". Pass")[0] for d in actual["diagnostics"]
                      if d["id"] == "FC012" and d["message"].startswith("Restricted API:")]
        require(Counter(restricted) == {"System.DateTime.Now": 5, "System.DateTime.UtcNow": 85,
                                        "System.Guid.NewGuid()": 26}, "operation drift")
        if not baseline:
            require(sites(actual, lambda d: True) == sites(expected, lambda d: True), "baseline mismatch")
        med = list(map(median, zip(*costs)))
        limits = baseline["profiles"][profile]["limits"] if baseline else [round(x * 1.5, 2) for x in med]
        rows = actual["diagnostics"]
        result["profiles"][profile] = dict(samples=costs, median=med, limits=limits,
            withinBudget=all(x <= y for x, y in zip(med, limits)), counts=Counter(d["id"] for d in rows))
        print(profile, result["profiles"][profile], flush=True)
        (a.output / f"{profile}.json").write_text(json.dumps(actual))
    result["complete"] = not a.retry
    result["retry"] = a.retry
    (a.output / "metrics.json").write_text(json.dumps(result, indent=2))
    require(all(p["withinBudget"] for p in result["profiles"].values()), "budget exceeded")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("source", "reference", "feed", "output"):
        parser.add_argument(arg, type=Path)
    parser.add_argument("--baseline", type=Path)
    parser.add_argument("--retry", choices=["strict", "pragmatic", "pragmatic-plus"])
    args = parser.parse_args()
    args.output.mkdir(mode=0o700, parents=True, exist_ok=False)
    (args.output / "metrics.json").write_text('{"complete": false}')
    with TemporaryDirectory() as root:
        run(args, Path(root))
