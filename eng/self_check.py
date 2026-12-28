"""Run the installed product against Product. All restores and mutations use disposable checkouts."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory

import release

POLICIES = "tests/product/ci"
CORE = "src/product/Core/CH.Architecture.Core.csproj"
CLI = "src/product/Cli/CH.Architecture.csproj"
PURITY = "src/product/Purity/CH.Architecture.Purity.csproj"
SOLUTION = f"{POLICIES}/Product.slnx"
GRAPH = {CLI: [CORE], CORE: [], PURITY: []}
RULES = {"core": ["FC012", "FC012U", "AR004"], "solution": ["AR002", "AR004"]}
# Only this merge base predates the Core policy. Never turn a deleted policy into an implicit pass.
BOOTSTRAP = "b21837ecef1d528732d465af4581ef4b9afe821e"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def git(root, *args):
    return subprocess.check_output(["git", "--no-replace-objects", *args], cwd=root, text=True).strip()


def install(temp, feed, version):
    # Do not resolve the analyzer from a consumer feed or a previous build's NuGet cache.
    env = dict(os.environ, NUGET_PACKAGES=str(temp / "packages"), DOTNET_NOLOGO="1",
               DOTNET_CLI_TELEMETRY_OPTOUT="1")
    config = temp / "NuGet.Config"
    config.write_text('<configuration><packageSources><clear/></packageSources></configuration>')
    subprocess.run(["dotnet", "tool", "install", "CH.Architecture", "--version", version,
                    "--tool-path", "tools", "--configfile", config, "--add-source", feed],
                   cwd=temp, env=env, check=True)
    tool = temp / "tools/ch-arch"
    require(subprocess.check_output([tool, "--version"], cwd=temp, env=env, text=True).strip() == version,
            "Installed CLI version mismatch")
    # Restrict the install, not the consumer's other dependencies.
    config.unlink()
    env.update(ChSelfVersion=version, ChSelfFeed=str(feed),
               CustomAfterMicrosoftCommonTargets=str(Path(__file__).with_name("SelfCheck.targets").resolve()))
    return tool, env


def validate(scope, action, json_result, sarif_result, ids=None):
    code, doc = json_result
    other, sarif = sarif_result
    run, = sarif["runs"]
    invocation, = run["invocations"]
    props = run["properties"]
    require(code == other == doc["exit"] == invocation["exitCode"] == 0 and
            doc["status"] == props["status"] == "pass" and invocation["executionSuccessful"] and
            doc["diagnostics"] == run["results"] == [], f"{scope} {action} did not pass. Inspect both reports.")
    target, name = ("project", CORE) if scope == "core" else ("solution", SOLUTION)
    require(doc["schema"] == "ch.architecture/1" and sarif["version"] == "2.1.0" and
            doc["covered"] == props["covered"] == RULES[scope] and doc[target] == props[target] == name and
            doc["policy"] == props["policy"] == f"{POLICIES}/{scope}.yaml", "Missing coverage or changed target")
    if action == "gate":
        gate = doc["gate"]
        require(doc["operation"] == props["operation"] == "gate" and gate == props["gate"] and
                (gate["requestedBase"], gate["base"], gate["head"]) == ids and
                not gate["policyChanged"] and gate["total"]["added"] == 0, "Incomplete PR comparison")
    elif scope == "solution":
        require(doc["projects"] == props["projects"] and len(doc["projects"]) == len(GRAPH) and
                {row["project"]: row["references"] for row in doc["projects"]} == GRAPH,
                "Expected just the three Product projects and CLI -> Core")


def validate_baseline(scope, result):
    code, doc = result
    require(code == 0 and doc["schema"] == "ch.architecture.baseline.result/1" and doc["action"] == "diff"
            and doc["path"] == f"{POLICIES}/{scope}.baseline.json"
            and doc["exit"] == 0 and doc["scanStatus"] == "pass" and doc["written"] is False
            and doc["policy"] == f"{POLICIES}/{scope}.yaml" and doc["changes"] == []
            and doc["total"] == {"existing": 0, "added": 0, "resolved": 0},
            f"{scope} baseline must stay clean. Review every addition or stale entry.")


def probe(tree, report):
    # A clean checkout alone cannot distinguish working rules from a silent analyzer.
    path = Path(CORE).parent / "ProductProbe.cs"
    with (tree / path).open("x") as file:
        file.write("internal class ProductProbe { public int Day => System.DateTime.UtcNow.Day; "
                   "public int Run(System.Func<int> f) => f(); }\n")
    before = git(tree, "rev-parse", "HEAD")
    git(tree, "add", "-f", path.as_posix())
    git(tree, "-c", "user.name=Self-check", "-c", "user.email=probe@example.invalid",
        "commit", "-qm", "Inject two Core violations in disposable clone")
    code, doc = report("probe-core", "core", "gate", "--base", before, "--head", git(tree, "rev-parse", "HEAD"))
    require(code == doc["exit"] == 1 and doc["status"] == "block" and
            doc["gate"]["total"]["added"] == 2 and
            {d["id"] for d in doc["diagnostics"] if d["file"] == path.as_posix()} == {"FC012", "FC012U"},
            "Packaged analyzer did not flag both injected effects")
    (tree / path).unlink()
    project = tree / CORE
    project.write_text(project.read_text().replace("</Project>",
        '<ItemGroup><ProjectReference Include="../Cli/CH.Architecture.csproj"/></ItemGroup></Project>'))
    code, doc = report("probe-solution", "solution", "check")
    require(code == doc["exit"] == 1 and doc["status"] == "block" and
            {d["id"] for d in doc["diagnostics"]} == {"AR002", "AR004"},
            "Missing forbidden reference or cycle diagnostic")


def check(repo, feed, out, base, head, temp):
    current = git(repo, "rev-parse", "HEAD")
    head = current if head is None else head
    require(all(re.fullmatch("[0-9a-f]{40}", sha) for sha in (base or current, head)), "Expected full commit IDs")
    version = release.verify(feed, base or current)
    tool, env = install(temp, feed, version)
    ids = None
    tree = temp / "product"
    git(repo, "clone", "-q", "--shared", "--no-checkout", str(repo), str(tree))
    git(tree, "checkout", "-q", "--detach", head)
    meta = {"tool": version, "builtFrom": base or current, "head": head}
    common = None
    if base:
        common = git(repo, "merge-base", base, head)
        ids = base, common, head
        changes = git(repo, "diff", "--name-only", "--no-renames", common, head, "--",
                      "src/CH.Purity", "src/product", POLICIES, "eng", ".github/workflows",
                      "Directory.Build.*", "Directory.Packages.props", "NuGet.Config", ".editorconfig", ".globalconfig")
        meta.update(mergeBase=common, changedInputs=changes.splitlines())
        if changes:
            print("::notice::Product or verification inputs changed. See comparison.json for the paths.")
        if any(path.startswith(("src/CH.Purity/", "src/product/Purity/", POLICIES + "/", "eng/",
                                ".github/workflows/")) for path in changes.splitlines()):
            print("::warning::Analyzer, policy or verification infrastructure changed. Review comparison.json.")
    (out / "comparison.json").write_text(json.dumps(meta, indent=2) + "\n")

    def report(label, scope, *args, fmt="json"):
        cmd = [tool, *args, "--policy", f"{POLICIES}/{scope}.yaml", "--format", fmt]
        path = out / f"{label}.{fmt}"
        with path.open("wb") as stream:
            result = subprocess.run(cmd, cwd=tree, env=env, stdout=stream, timeout=600)
        print(f"{path.name} exit {result.returncode}", flush=True)
        return result.returncode, json.loads(path.read_bytes())

    # Seed the isolated cache exclusively from this pair before any solution restore.
    subprocess.run(["dotnet", "restore", CORE, "--source", feed, "-p:Configuration=Release", "-nodeReuse:false"],
                   cwd=tree, env=env, check=True, timeout=300)
    if not base:
        subprocess.run(["dotnet", "restore", SOLUTION, "-p:Configuration=Release", "-m:1", "-nodeReuse:false"],
                       cwd=tree, env=env, check=True, timeout=300)
    inventory = git(tree, "ls-files", "src/product/*.csproj").splitlines()
    require(sorted(inventory) == sorted(GRAPH), "Every Product project must be in the checked solution")
    items = subprocess.check_output(["dotnet", "msbuild", CORE, "-nologo", "-p:Configuration=Release",
                                     "-getItem:Compile"], cwd=tree, env=env, timeout=120)
    compiled = {Path(item["FullPath"]) for item in json.loads(items)["Items"]["Compile"]}
    tracked = {tree / path for path in git(tree, "ls-files", "src/product/Core/*.cs").splitlines()}
    require(tracked and tracked <= compiled, "A tracked Product Core source is missing from Compile")
    errors = []
    for scope in RULES:
        bootstrap = base and common == BOOTSTRAP and scope == "core"
        action = "gate" if base and not bootstrap else "check"
        args = ["gate", "--base", base, "--head", head] if action == "gate" else ["check"]
        if bootstrap:
            print("Core policy introduction on DEV-08B. Require a full clean Core check and baseline.")
        try:
            label = f"{scope}-{action}"
            results = [report(label, scope, *args, fmt=fmt) for fmt in ("json", "sarif")]
            if action == "check":
                diff = report(f"{scope}-baseline", scope, "baseline", "diff", "--baseline",
                              f"{POLICIES}/{scope}.baseline.json")
                validate_baseline(scope, diff)
            validate(scope, action, *results, ids)
            if base and common != BOOTSTRAP:
                path = f"{POLICIES}/{scope}.baseline.json"
                require(git(repo, "rev-parse", f"{common}:{path}") == git(repo, "rev-parse", f"{head}:{path}"),
                        f"PR changed the committed {scope} baseline")
        except (ValueError, KeyError, TypeError) as exc:
            errors.append(f"{scope} {action}: {exc}")
    require(not errors, "\n".join(errors))
    if not base:
        probe(tree, report)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, required=True)
    parser.add_argument("--reports", type=Path, required=True)
    parser.add_argument("--base")
    parser.add_argument("--head")
    args = parser.parse_args()
    if (args.base is None) != (args.head is None) or args.base == "" or args.head == "":
        parser.error("Supply both --base and --head for a PR comparison")
    args.reports.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix="ch-self-") as folder:
        check(Path.cwd(), args.feed.resolve(), args.reports.resolve(), args.base, args.head, Path(folder))


if __name__ == "__main__":
    main()
