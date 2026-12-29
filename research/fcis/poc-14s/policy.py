"""Check with the installed packages that a marker changes no finding, baseline or gate decision."""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
MARKER = "[System.Diagnostics.Contracts.Pure] "
EXITS = {"pass": 0, "block": 1, "review": 3}
CLEAN = "public static class Rules { }\n"
BODIES = {
    "calculation": ("int units", "units * 100", [], "pass", "pass"),
    "delegate": ("System.Func<int> f", "f()", ["FC012U"], "review", "block"),
    "id": ("", "System.Guid.NewGuid()", ["FC012"], "block", "block"),
    "both": ("System.Func<int> f", "(f(), System.Guid.NewGuid())", ["FC012", "FC012U"], "block", "block"),
}


def check(condition, why):
    if not condition:
        raise AssertionError(why)


class Repo:
    """One disposable Core with its own history. The tool and package cache are shared."""

    def __init__(self, root, name, unresolved, major):
        self.path, self.tool = root / name, root / "tools/ch-arch"
        self.env = environment(root)
        core = self.path / "Core"
        core.mkdir(parents=True)
        (self.path / ".gitignore").write_text("bin/\nobj/\n")
        (self.path / "NuGet.Config").write_text(source(root))
        (core / "Core.csproj").write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0'
                                          "</TargetFramework></PropertyGroup></Project>\n")
        (core / "Rules.cs").write_text(CLEAN)
        self.git("init", "-q")
        self.arch("init", "--template", "fcis")
        policy = self.path / "architecture.yaml"
        text = policy.read_text()
        changed = re.sub(r"(?m)^unresolved: \w+", "unresolved: " + unresolved, text)
        check(f"\nunresolved: {unresolved}" in changed, text)
        policy.write_text(changed)
        self.clean = self.commit("clean")

    def run(self, *args, codes=(0,)):
        result = subprocess.run(args, cwd=self.path, env=self.env, capture_output=True, text=True, timeout=300)
        check(result.returncode in codes, (args, result.returncode, result.stdout[-1500:], result.stderr[-500:]))
        return result.returncode, result.stdout

    def git(self, *args):
        return self.run("git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid", *args)[1].strip()

    def commit(self, message):
        self.git("add", "-A")
        self.git("commit", "-qm", message)
        return self.git("rev-parse", "HEAD")

    def write(self, files):
        for name, text in files.items():
            (self.path / "Core" / name).write_text(text)

    def arch(self, *args, codes=(0,)):
        return self.run(self.tool, *args, codes=codes)

    def report(self, *args):
        code, out = self.arch(*args, "--format", "json", codes=(0, 1, 3))
        data = json.loads(out)
        check(data["exit"] == code == EXITS[data["status"]], data)
        return data


def environment(root):
    home = str(root / "home")
    return dict(os.environ, HOME=home, DOTNET_CLI_HOME=home, NUGET_PACKAGES=str(root / "packages"),
                DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")


def source(root):
    return f'<configuration><packageSources><clear/><add key="feed" value="{root / "feed"}"/></packageSources></configuration>\n'


def mark(text):
    """Insert the marker before each public method. The edits are enough to restore the original bytes."""
    edits, lines = {}, text.splitlines(keepends=True)
    for number, line in enumerate(lines, 1):
        if match := re.match(r"\s+(?=public [^=({;]*\()", line):
            edits[number] = match.end() + 1
            lines[number - 1] = line[:match.end()] + MARKER + line[match.end():]
    return "".join(lines), edits


def unmark(text, edits):
    lines = text.splitlines(keepends=True)
    for number, column in edits.items():
        line = lines[number - 1]
        check(line[column - 1:].startswith(MARKER), f"no marker at {number}:{column}")
        lines[number - 1] = line[:column - 1] + line[column - 1 + len(MARKER):]
    return "".join(lines)


def digest(text):
    return hashlib.sha256(text.encode()).hexdigest()


def findings(report, maps):
    """Diagnostics as a multiset, with columns mapped back to the unmarked file."""
    rows = Counter()
    for d in report["diagnostics"]:
        start = maps.get(Path(d["file"]).name, {}).get(d["line"])
        column = d["column"] - len(MARKER) if start and d["column"] >= start + len(MARKER) else d["column"]
        rows[d["id"], d["severity"], d["file"], d["line"], column, d["message"]] += d.get("count", 1)
    return rows


def isolated(root, name, unresolved, major):
    parameters, body, expected, review, block = BODIES[name]
    status = review if unresolved == "review" else block
    repo = Repo(root, f"{name}-{unresolved}", unresolved, major)
    kind = "(int, System.Guid)" if name == "both" else "System.Guid" if name == "id" else "int"
    plain = f"public static class Rules\n{{\n    public static {kind} Run({parameters}) => {body};\n}}\n"
    marked, edits = mark(plain)
    check(len(edits) == 1 and unmark(marked, edits) == plain, "marker did not round trip")
    commits = []
    for text in (plain, marked):
        repo.write({"Rules.cs": text})
        commits.append(repo.commit("rule"))
        scan = repo.report("check")
        check(scan["status"] == status and sorted(d["id"] for d in scan["diagnostics"]) == expected, (name, unresolved, scan))
        gate = repo.report("gate", "--base", repo.clean)
        check(gate["status"] == status and gate["gate"]["total"] == {"existing": 0, "added": len(expected), "resolved": 0}, gate)
    gate = repo.report("gate", "--base", commits[0])
    check(gate["status"] == "pass" and gate["gate"]["total"] == {"existing": len(expected), "added": 0, "resolved": 0}, gate)
    return f"{name}/{unresolved}: {status}"


def paired(root, unresolved, major):
    """The public 14I and 14J controls stand in for the private 14H sample."""
    repo = Repo(root, "paired-" + unresolved, unresolved, major)
    originals = {f"{suite}.cs": (HERE.parent / f"poc-{suite}/Cases.cs").read_text() for suite in ("14i", "14j")}
    hashes = {name: digest(text) for name, text in originals.items()}
    marked, maps = {}, {}
    for name, text in originals.items():
        marked[name], maps[name] = mark(text)
        check(digest(unmark(marked[name], maps[name])) == hashes[name], "marking is not reversible")
        edited = marked[name].replace("=>", "=>  ", 1)
        check(digest(unmark(edited, maps[name])) != hashes[name], "a body edit was accepted")
    repo.write(originals)
    base = repo.commit("cases")
    before = repo.report("check")
    repo.arch("baseline", "create")
    repo.commit("baseline")
    repo.write(marked)
    repo.commit("markers")
    after = repo.report("check")
    first, second = findings(before, {}), findings(after, maps)
    check(first == second and before["status"] == after["status"], ("lost", first - second, "added", second - first))
    broken = json.loads(json.dumps(after))
    repeated = next(d for d in broken["diagnostics"] if sum(x["file"] == d["file"] and x["line"] == d["line"] for x in broken["diagnostics"]) > 1)
    broken["diagnostics"].remove(repeated)
    check(findings(broken, maps) != first, "a dropped finding was not noticed")
    diff = json.loads(repo.arch("baseline", "diff", "--format", "json")[1])
    total = diff["total"]
    check(total["added"] == 0 and total["resolved"] == 0 and total["existing"] == sum(first.values()), total)
    gate = repo.report("gate", "--base", base)
    check(gate["status"] == "pass" and gate["gate"]["total"]["added"] == gate["gate"]["total"]["resolved"] == 0, gate)
    return f"paired/{unresolved}: {sum(len(m) for m in maps.values())} markers, {sum(first.values())} findings unchanged"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("feed", type=Path)
    parser.add_argument("major", type=int, choices=(10, 11))
    parser.add_argument("--only", choices=("paired", "isolated"), help="Run one half, so that CI can split the work")
    args = parser.parse_args()
    tool, = [p for p in args.feed.glob("CH.Architecture.*.nupkg") if ".Purity." not in p.name]
    with TemporaryDirectory() as tmp:
        root = Path(tmp).resolve()
        (root / "feed").symlink_to(args.feed.resolve())
        (root / "NuGet.Config").write_text(source(root))
        subprocess.run(["dotnet", "tool", "install", "CH.Architecture", "--tool-path", "tools", "--version",
                        tool.stem.removeprefix("CH.Architecture.")], cwd=root, env=environment(root), check=True, capture_output=True, timeout=300)
        # Fill the shared package cache once before the parallel runs.
        Repo(root, "warm", "review", args.major).report("check")
        with ThreadPoolExecutor(os.cpu_count()) as pool:
            runs = [pool.submit(paired, root, mode, args.major) for mode in ("review", "block") if args.only != "isolated"]
            runs += [pool.submit(isolated, root, name, mode, args.major) for name in BODIES for mode in ("review", "block")
                     if args.only != "paired"]
            for run in runs:
                print(run.result(), flush=True)


if __name__ == "__main__":
    main()
