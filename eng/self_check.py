"""Run the installed product against Product. All restores and mutations use disposable checkouts."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

import release

POLICIES = "tests/product/ci"
CORE = "src/product/Core/CH.Architecture.Core.csproj"
CLI = "src/product/Cli/CH.Architecture.csproj"
PURITY = "src/product/Purity/CH.Architecture.Purity.csproj"
SOLUTION = f"{POLICIES}/Product.slnx"
DISCOVERY = "src/product/Discovery/CH.Architecture.Discovery.csproj"
GRAPH = {CLI: [CORE], CORE: [], PURITY: [], DISCOVERY: []}
RULES = {"core": ["FC012", "FC012U", "AR004"], "solution": ["AR002", "AR004"]}
# Files that decide how Product is built or verified. A (glob) star stops at a slash.
INFRASTRUCTURE = ["src/CH.Purity", "src/product/Purity", "src/product/Discovery", POLICIES, "eng", ".github/workflows", ":(glob)src/*",
                  ":(glob)src/product/*", ":(glob)Directory.Build.*", "Directory.Packages.props", "global.json",
                  ":(icase)nuget.config", ".editorconfig", ".globalconfig"]


def require(condition, message):
    if not condition:
        raise ValueError(message)


def git(root, *args):
    return subprocess.check_output(["git", "--no-replace-objects", *args], cwd=root, text=True).strip()


def exists(repo, commit, path):
    return subprocess.run(["git", "cat-file", "-e", f"{commit}:{path}"], cwd=repo,
                          stderr=subprocess.DEVNULL).returncode == 0


def changed(repo, before, after, paths):
    output = git(repo, "diff", "-z", "--name-only", "--no-renames", before, after, "--", *paths)
    return output.split("\0")[:-1]


def members(tree):
    """Read the projects from the scanned commit, so that a PR can add one to the solution and its policy."""
    paths = [node.get("Path") for node in ET.parse(tree / SOLUTION).iter("Project")]
    return [os.path.normpath(f"{POLICIES}/{path}") for path in paths]


def plain(text):
    # Names come from the checked code. Keep them on one line and never form a CI logging command.
    return re.sub(r"[\x00-\x1f\x7f-\x9f\u2028\u2029]+", " ", str(text)).replace("##", "# #")


def show(label, doc):
    """Name the findings in the log, so nobody has to open the artifact first."""
    if "changes" in doc:
        rows = [(c["key"]["severity"], c["key"]["rule"], c["file"], c["line"], c["example"])
                for c in doc["changes"] if c["delta"]["added"]]
    else:
        rows = [(d["severity"], d["id"], d.get("file"), d.get("line"), d["message"]) for d in doc["diagnostics"]]
    rows.sort(key=lambda row: row[0] != "error")
    for severity, rule, file, line, message in rows[:20]:
        place = f"{file}:{line} " if file and line and line > 0 else f"{file} " if file else ""
        print(plain(f"- {label} {severity} {rule} {place}{message}"))
    if len(rows) > 20:
        print(f"- {len(rows) - 20} more in {label}.json")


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
    """Return True when the only open question is a policy change that a person has to review."""
    code, doc = json_result
    other, sarif = sarif_result
    run, = sarif["runs"]
    invocation, = run["invocations"]
    props = run["properties"]
    require(code == other == doc["exit"] == invocation["exitCode"] and doc["status"] == props["status"] and
            [d["id"] for d in doc["diagnostics"]] == [r["ruleId"] for r in run["results"]],
            f"{scope} {action} reports disagree. Inspect both.")
    found = sorted({d["id"] for d in doc["diagnostics"]})
    # Exit 3 also covers new findings under a looser policy. Accept the policy change alone.
    review = action == "gate" and code == 3 and doc["status"] == "review" and found == ["GATE003"]
    require(review or code == 0 and doc["status"] == "pass" and not found,
            f"{scope} {action} returned {doc['status']} (exit {code}): {', '.join(found) or 'no diagnostic'}")
    require(invocation["executionSuccessful"], f"{scope} {action} did not finish")
    target, name = ("project", CORE) if scope == "core" else ("solution", SOLUTION)
    require(doc["schema"] == "ch.architecture/1" and sarif["version"] == "2.1.0" and
            doc["covered"] == props["covered"] == RULES[scope] and doc[target] == props[target] == name and
            doc["policy"] == props["policy"] == f"{POLICIES}/{scope}.yaml", "Missing coverage or changed target")
    if action == "gate":
        gate = doc["gate"]
        require(doc["operation"] == props["operation"] == "gate" and gate == props["gate"] and
                (gate["requestedBase"], gate["base"], gate["head"]) == ids and
                gate["policyChanged"] == review and gate["total"]["added"] == 0, "Incomplete PR comparison")
    elif scope == "solution":
        require(doc["projects"] == props["projects"] and len(doc["projects"]) == len(GRAPH) and
                {row["project"]: row["references"] for row in doc["projects"]} == GRAPH,
                "Expected just the four Product projects and CLI -> Core")
    return review


def validate_baseline(scope, result):
    code, doc = result
    require(code == 0 and doc["schema"] == "ch.architecture.baseline.result/1" and doc["action"] == "diff"
            and doc["path"] == f"{POLICIES}/{scope}.baseline.json"
            and doc["exit"] == 0 and doc["scanStatus"] == "pass" and doc["written"] is False
            and doc["policy"] == f"{POLICIES}/{scope}.yaml" and doc["changes"] == []
            and doc["total"] == {"existing": 0, "added": 0, "resolved": 0},
            f"{scope} baseline must stay clean. Review every addition or stale entry.")


def commit(tree, path, message):
    git(tree, "add", "-f", path)
    git(tree, "-c", "user.name=Self-check", "-c", "user.email=probe@example.invalid", "commit", "-qm", message)
    return git(tree, "rev-parse", "HEAD")


def probe(tree, report):
    # A policy change alone asks for a review. It must not look like a violation, or like a plain pass.
    before = git(tree, "rev-parse", "HEAD")
    policy = f"{POLICIES}/core.yaml"
    with (tree / policy).open("a") as file:
        file.write("# Probe\n")
    after = commit(tree, policy, "Change only the policy in disposable clone")
    results = [report("probe-policy", "core", "gate", "--base", before, "--head", after, fmt=fmt)
               for fmt in ("json", "sarif")]
    require(validate("core", "gate", *results, (before, before, after)), "Policy change did not ask for a review")
    # A clean checkout alone cannot distinguish working rules from a silent analyzer.
    path = Path(CORE).parent / "ProductProbe.cs"
    with (tree / path).open("x") as file:
        file.write("internal class ProductProbe { public int Day => System.DateTime.UtcNow.Day; "
                   "public int Run(System.Func<int> f) => f(); }\n")
    head = commit(tree, path.as_posix(), "Inject two Core violations in disposable clone")
    code, doc = report("probe-core", "core", "gate", "--base", after, "--head", head)
    require(code == doc["exit"] == 1 and doc["status"] == "block" and
            doc["gate"]["total"]["added"] == 2 and
            {d["id"] for d in doc["diagnostics"] if d["file"] == path.as_posix()} == {"FC012", "FC012U"},
            "Packaged analyzer did not flag both injected effects")
    (tree / path).unlink()
    project = tree / CORE
    project.write_text(project.read_text().replace("</Project>",
        '<ItemGroup><ProjectReference Include="../Cli/CH.Architecture.csproj"/></ItemGroup></Project>'))
    code, doc = report("probe-solution", "solution", "check")
    require(report("probe-solution", "solution", "check", fmt="html") == code,
            "HTML lost the blocking decision for the forbidden reference or cycle")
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
    introducing = False
    reviews = []
    if base:
        common = git(repo, "merge-base", base, head)
        ids = base, common, head
        infrastructure = changed(repo, common, head, INFRASTRUCTURE)
        inputs = sorted({*infrastructure, *changed(repo, common, head, ["src/product", "tests/product"])})
        meta.update(mergeBase=common, changedInputs=inputs)
        if inputs:
            print("::notice::Product or verification inputs changed. See comparison.json for the paths.")
        if any(not path.endswith(".md") for path in infrastructure):
            print("::warning::Analyzer, policy, build or verification files changed. Review comparison.json.")
        # The first PR adds the Core policy, so there is nothing to compare yet. Decide from the target branch:
        # a policy deleted by the PR is never an introduction.
        policy = f"{POLICIES}/core.yaml"
        introducing = not exists(repo, base, policy)
        require(introducing or exists(repo, common, policy),
                f"This branch started before {policy} existed. Merge the target branch into it and run again.")
        for scope in RULES:
            if not introducing and f"{POLICIES}/{scope}.baseline.json" in inputs:
                # It cannot hide a finding here: gate ignores it, and self-check requires it to stay empty.
                reviews.append(f"The PR changes the {scope} baseline.")
    (out / "comparison.json").write_text(json.dumps(meta, indent=2) + "\n")

    def report(label, scope, *args, fmt="json"):
        cmd = [tool, *args, "--policy", f"{POLICIES}/{scope}.yaml", "--format", fmt]
        path = out / f"{label}.{fmt}"
        with path.open("wb") as stream:
            result = subprocess.run(cmd, cwd=tree, env=env, stdout=stream, timeout=600)
        print(f"{path.name} exit {result.returncode}", flush=True)
        if fmt == "html":
            with path.open("rb") as stream:
                require(stream.readline().strip() == b"<!doctype html>", f"Missing HTML report for {label}")
            return result.returncode
        return result.returncode, json.loads(path.read_bytes())

    # Seed the isolated cache exclusively from this pair before any solution restore.
    seed = subprocess.run(["dotnet", "restore", CORE, "--source", feed, "-p:Configuration=Release",
                           "-nodeReuse:false"], cwd=tree, env=env, timeout=300)
    require(seed.returncode == 0, "Core restore failed. Core must not depend on NuGet packages, "
            "so only the Product feed is available to it.")
    if not base:
        subprocess.run(["dotnet", "restore", SOLUTION, "-p:Configuration=Release", "-m:1", "-nodeReuse:false"],
                       cwd=tree, env=env, check=True, timeout=300)
    inventory = git(tree, "ls-files", "src/product/*.csproj").splitlines()
    require(sorted(inventory) == sorted(members(tree)), f"Every Product project must be in {SOLUTION}")
    items = subprocess.check_output(["dotnet", "msbuild", CORE, "-nologo", "-p:Configuration=Release",
                                     "-getItem:Compile"], cwd=tree, env=env, timeout=120)
    compiled = {Path(item["FullPath"]) for item in json.loads(items)["Items"]["Compile"]}
    tracked = {tree / path for path in git(tree, "ls-files", "src/product/Core/*.cs").splitlines()}
    require(tracked and tracked <= compiled, "A tracked Product Core source is missing from Compile")
    errors = []
    for scope in RULES:
        action = "gate" if base and not (introducing and scope == "core") else "check"
        args = ["gate", "--base", base, "--head", head] if action == "gate" else ["check"]
        if base and action == "check":
            print("The target branch has no Core policy yet. Require a full clean Core check and baseline.")
        try:
            label = f"{scope}-{action}"
            results = [report(label, scope, *args, fmt=fmt) for fmt in ("json", "sarif")]
            show(label, results[0][1])
            require(report(label, scope, *args, fmt="html") == results[0][0],
                    f"{label} HTML and JSON exit codes disagree")
            if validate(scope, action, *results, ids):
                reviews.append(f"The PR changes the {scope} policy. No other finding was added.")
            if action == "check":
                diff = report(f"{scope}-baseline", scope, "baseline", "diff", "--baseline",
                              f"{POLICIES}/{scope}.baseline.json")
                show(f"{scope}-baseline", diff[1])
                validate_baseline(scope, diff)
        except (ValueError, KeyError, TypeError) as exc:
            errors.append(f"{scope} {action}: {exc}")
    for review in reviews:
        print(f"::warning title=Review needed::{review}")
    require(not errors, "\n".join(errors))
    if not base:
        # Exercise adoption under the same custom analyzer import as the regular Product check.
        code, adoption = report("core-adoption", "core", "adopt", "--project", CORE,
                                "--baseline", f"{POLICIES}/core.baseline.json")
        require(code == adoption["exit"] == 0 and adoption["status"] == "pass" and
                adoption["assessment"]["analyzerInstalled"] and adoption["assessment"]["profile"] == "strict" and
                adoption["baseline"]["mode"] == "compare" and adoption["baseline"]["written"] is False and
                adoption["baseline"]["changes"] == [] and adoption["discovery"]["entities"] and
                sorted(adoption["covered"]) == sorted(RULES["core"]),
                "Adoption lost coverage or disagreed with the Product Core baseline")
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
        try:
            check(Path.cwd(), args.feed.resolve(), args.reports.resolve(), args.base, args.head, Path(folder))
        except ValueError as exc:
            sys.exit("\n".join(f"::error title=Product self-check::{plain(line)}" for line in str(exc).splitlines()))


if __name__ == "__main__":
    main()
