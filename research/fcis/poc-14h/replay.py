"""Local-only replay of a trusted, isolated Domain snapshot. Requires psutil."""
import argparse
from collections import Counter
from hashlib import sha256
import json
from math import isfinite
import os
from pathlib import Path
import shutil
from statistics import median
import subprocess
from tempfile import TemporaryDirectory
from time import monotonic, sleep

PROFILES = ("strict", "pragmatic", "pragmatic-plus")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def sites(report, predicate):
    return Counter((d["file"], d["line"], d["column"], d["id"], d["severity"], d["message"])
                   for d in report["diagnostics"] if predicate(d))


def fixed(d):
    return d["id"] in ("FC012", "FC012M")


def check_baseline(baseline, freeze, packages, cli):
    require(isinstance(baseline, dict) and baseline.get("complete") is True and
            baseline.get("freeze") == freeze, "benchmark drift or incomplete baseline")
    require(baseline.get("packages", {}).get(cli) == packages[cli], "CLI package changed")
    for name in PROFILES:
        record = baseline.get("profiles", {}).get(name, {})
        samples = record.get("samples", [])
        require(len(samples) == 3 and all(len(pair) == 2 and all(
            type(v) in (int, float) and isfinite(v) and v > 0 for v in pair
        ) for pair in samples), "invalid baseline samples")
        med = list(map(median, zip(*samples)))
        require(record.get("median") == med and record.get("limits") == [round(x * 1.5, 2) for x in med],
                "invalid baseline limits")


def check_report(report):
    require(report["status"] == "block" and report["exit"] == 1 and
            report["schema"] == "ch.architecture/1" and "summary" not in report and
            report["covered"] == ["FC012", "FC012U", "AR004"] and report["diagnostics"] and
            all("count" not in d and (d["id"], d["severity"]) in {
                ("FC012", "error"), ("FC012M", "warning"), ("FC012U", "warning")
            } for d in report["diagnostics"]), "incomplete report or unexpected verdict")


def scan(root, env, tool):
    import psutil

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
        check_report(report)
        return report, cost


def run(a, work):
    original = json.loads((a.reference / "summary.json").read_bytes())
    source = work / "consumer"
    shutil.copytree(a.source, source, ignore=shutil.ignore_patterns("bin", "obj"))
    files = sorted(p for p in source.rglob("*") if p.is_file() and p.name != "architecture.yaml")
    require(sum(p.suffix == ".cs" for p in files) == original["files"] == 160, "wrong snapshot")
    pins = {str(p.relative_to(source)): digest(p) for p in files}
    for profile in PROFILES:
        for ext in ["yaml", "json"]:
            path = a.reference / f"{profile}.{ext}"
            require(path.name not in pins, "reference name collides with source input")
            pins[path.name] = digest(path)
    sdk = original["sdk"]
    freeze = dict(snapshot=original["sha256"], sdk=sdk, product=original["product"], inputs=pins)
    require(not a.retry or a.baseline is not None, "a retry requires the original benchmark")
    baseline = None
    (source / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
    (source / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/><add key="local" value="../feed"/></packageSources></configuration>')
    shutil.copytree(a.feed, work / "feed")
    packages = {p.name: digest(p) for p in (work / "feed").glob("*.nupkg")}
    cli, = [p for p in packages if p.startswith("CH.Architecture.") and ".Purity." not in p]
    version = cli.removeprefix("CH.Architecture.").removesuffix(".nupkg")
    require(set(packages) == {cli, f"CH.Architecture.Purity.{version}.nupkg"}, "expected one matching package pair")
    if a.baseline is not None:
        baseline = json.loads(a.baseline.read_bytes())
        check_baseline(baseline, freeze, packages, cli)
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
    for profile in ([a.retry] if a.retry else PROFILES):
        expected = json.loads((a.reference / f"{profile}.json").read_bytes())
        check_report(expected)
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
        if baseline is None:
            require(sites(actual, lambda d: True) == sites(expected, lambda d: True), "baseline mismatch")
        med = list(map(median, zip(*costs)))
        limits = baseline["profiles"][profile]["limits"] if baseline is not None else [round(x * 1.5, 2) for x in med]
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
