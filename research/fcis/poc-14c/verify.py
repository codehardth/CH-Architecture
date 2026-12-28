"""Check reports that outgrow the pipe between the CLI and its compiler adapter."""

import argparse
from collections import Counter
from importlib.util import module_from_spec, spec_from_file_location
import json
import os
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "core/poc-core05"))
import verify as core05  # noqa: E402

# Both harnesses are called verify.py.
SPEC = spec_from_file_location("poc14d", HERE.parent / "poc-14d/verify.py")
poc14d = module_from_spec(SPEC)
SPEC.loader.exec_module(poc14d)

SNAPSHOT = HERE / "results/evidence.json"
CODES, DOMAIN, require = poc14d.CODES, poc14d.DOMAIN, poc14d.require
OLD_LIMIT, LIMIT = 1024 * 1024, 16 * 1024 * 1024
# JSON escapes each Thai character to six bytes, so long names reach the limit with a buildable project.
LONG = "/".join(["โฟลเดอร์ทดสอบเส้นทางยาวสำหรับรายงานขนาดใหญ่"] * 10)
CLOCK = "    public static int M{0}() => System.DateTime.UtcNow.Day;\n"
OPAQUE = "    public static int M{0}(System.Func<int> next) => next();\n"
WRITE = "    public void M{0}(int value) => Total = value;\n"

# Stands in front of dotnet. It records or damages the adapter's answer and leaves every build alone.
SHIM = '''#!{python} -I
import json, os, subprocess, sys
real, mode, log = {real!r}, os.environ.get("CH_FAULT", ""), {log!r}
if "--adapter" not in sys.argv:
    os.execv(real, [real, *sys.argv[1:]])
data = sys.stdin.buffer.read()
child = subprocess.run([real, *sys.argv[1:]], input=data, stdout=subprocess.PIPE)
out = child.stdout
if json.loads(data)["operation"] == "check":
    open(log, "w").write(str(len(out)))
    reply = json.loads(out)
    rows = reply["evidence"].get("diagnostics")
    if mode == "truncated":
        out = out[: len(out) // 2]
    elif mode == "flood":
        out += b" " * {limit}
    elif mode == "drop-half":
        del rows[::2]
    elif mode == "lower-count":
        rows[0]["count"] -= 1
    elif mode == "drop-count":
        del rows[0]["count"]
    elif mode == "empty":
        reply["evidence"].update(diagnostics=[], findings=0)
        reply["status"] = "pass"
        child.returncode = 0
    if mode in ("drop-half", "lower-count", "drop-count", "empty"):
        out = json.dumps(reply).encode()
sys.stdout.buffer.write(out)
sys.stdout.buffer.flush()
sys.exit(child.returncode)
'''


def source(name, line, count, kind="static class", before=""):
    body = "".join(line.format(i) for i in range(count))
    return f"namespace Shop;\npublic {kind} {name}\n{{\n{before}{body}}}\n"


class Case:
    def __init__(self, repo, log):
        self.repo, self.log = repo, log
        repo.init()

    def fault(self, mode):
        self.repo.env["CH_FAULT"] = mode

    def check(self, verdict, formats=False):
        """Return the JSON report. With formats, SARIF and text must carry the same decision and counts."""
        exit = CODES[verdict]
        run = ["ch-arch", "check", "--format"]
        report = json.loads(self.repo.run([*run, "json"], exit))
        require(report["status"] == verdict and report["exit"] == exit, report["status"])
        if not formats:
            return report
        (sarif,) = json.loads(self.repo.run([*run, "sarif"], exit))["runs"]
        text = self.repo.run([*run, "text"], exit).splitlines()
        rows = report["diagnostics"]
        require(
            sarif["properties"]["status"] == verdict
            and sarif["properties"].get("summary") == report.get("summary")
            and [(r["ruleId"], r.get("occurrenceCount")) for r in sarif["results"]]
            == [(d["id"], d.get("count")) for d in rows],
            "SARIF disagrees",
        )
        require(text[-1].startswith(verdict + " ") and f"{len(rows)} diagnostic(s)" in text[-1], text[-1])
        if "summary" in report:
            note = f"summarized · {report['summary']['findings']} findings in {len(rows)} entries"
            require(text[-2].startswith(note), text[-2])
        return report

    def failed(self, expected):
        report = json.loads(self.repo.run(["ch-arch", "check", "--format", "json"], 2))
        (issue,) = report["diagnostics"]
        require(
            report["status"] == "check-failed" and report["covered"] == [] and issue["id"] == "AR006"
            and expected in issue["message"],
            report,
        )
        return "check-failed " + issue["message"]

    def bytes(self):
        return int(self.log.read_text())


def summarized(report, expected):
    """expected maps (file, rule) to (first line, count)."""
    rows = report["diagnostics"]
    require(
        {(d["file"], d["id"]): (d["line"], d["count"]) for d in rows} == expected and len(rows) == len(expected),
        "wrong first locations or counts",
    )
    total = sum(count for _, count in expected.values())
    require(report["summary"] == dict(findings=total, entries=len(expected)), report["summary"])
    counts = Counter()
    for (_, rule), (_, count) in expected.items():
        counts[rule] += count
    return dict(status=report["status"], entries=len(expected), findings=dict(counts))


def cases(new, log):
    passed = {}

    # Too large for the old pipe, small enough to list in full.
    case = Case(new("full"), log)
    expected = set()
    for f in range(40):
        name = f"Shop.Domain/Rules/Pricing{f:02}.cs"
        case.repo.write(name, source(f"Pricing{f:02}", CLOCK, 150))
        expected |= {(name, 4 + i, "FC012") for i in range(150)}
    report = case.check("block", formats=True)
    require(OLD_LIMIT < case.bytes() < LIMIT, case.bytes())
    found = [(d["file"], d["line"], d["id"]) for d in report["diagnostics"]]
    require(set(found) == expected and len(found) == len(expected) and "summary" not in report, "lost findings")
    passed["full-report"] = dict(status="block", findings=len(found), summary=None)
    case.fault("truncated")
    passed["truncated"] = case.failed("invalid-response")
    case.fault("drop-half")
    passed["drop-half"] = case.failed("purity-evidence")
    case.fault("empty")
    passed["empty"] = case.failed("purity-evidence")
    case.fault("flood")
    passed["flood"] = case.failed("output-limit")

    # Beyond the new limit. Each file keeps its first location and count per rule.
    case = Case(new("summary"), log)
    expected = {}
    for f in range(40):
        name = f"Shop.Domain/{LONG}/Rules{f:02}.cs"
        text = source(f"Rules{f:02}", CLOCK, 200)
        text += source(f"Hooks{f:02}", OPAQUE, 50).replace("namespace Shop;\n", "")
        case.repo.write(name, text)
        expected[name, "FC012"] = 4, 200
        expected[name, "FC012U"] = 207, 50
    report = case.check("block", formats=True)
    passed["summarized-block"] = summarized(report, expected)
    require(case.bytes() < OLD_LIMIT, case.bytes())
    case.fault("lower-count")
    passed["lower-count"] = case.failed("purity-evidence")
    case.fault("drop-count")
    passed["drop-count"] = case.failed("purity-evidence")

    # Warnings alone stay a review and still follow the unresolved setting.
    case = Case(new("summary-review"), log)
    # This fixture otherwise promotes every warning to an error.
    props = case.repo.read("Directory.Build.props")
    case.repo.write("Directory.Build.props", props.replace("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", ""))
    expected = {}
    for f in range(40):
        name = f"Shop.Domain/{LONG}/Hooks{f:02}.cs"
        case.repo.write(name, source(f"Hooks{f:02}", OPAQUE, 250))
        expected[name, "FC012U"] = 4, 250
    passed["summarized-review"] = summarized(case.check("review"), expected)
    policy = case.repo.read("architecture.yaml")
    require("unresolved: review" in policy, policy)
    case.repo.write("architecture.yaml", policy.replace("unresolved: review", "unresolved: block"))
    require(summarized(case.check("block"), expected)["entries"] == 40, "strict summary")
    passed["summarized-unresolved-block"] = "block"

    # The Pragmatic profile must see which findings belong to an entity after they are grouped.
    case = Case(new("summary-pragmatic"), log)
    expected, names = {}, []
    for f in range(40):
        name = f"Shop.Domain/{LONG}/Order{f:02}.cs"
        case.repo.write(name, source(f"Order{f:02}", WRITE, 250, "class", "    public int Total { get; private set; }\n"))
        expected[name, "FC012M"] = 5, 250
        names.append(f"Shop.Order{f:02}")
    case.repo.write(
        "architecture.yaml",
        policy.rstrip("\n") + f"\npurity:\n  profile: pragmatic\n  entities: [{', '.join(names)}]\n",
    )
    passed["summarized-pragmatic"] = summarized(case.check("review"), expected)
    first = f"Shop.Domain/{LONG}/Order00.cs"
    case.repo.write(first, case.repo.read(first) + "public static class Late { public static int Day => System.DateTime.UtcNow.Day; }\n")
    expected[first, "FC012"] = 256, 1
    passed["one-forbidden-among-reviews"] = summarized(case.check("block"), expected)

    # Even one entry per file can be too much. The result is then incomplete, never a pass.
    case = Case(new("too-many"), log)
    for f in range(7000):
        case.repo.write(f"Shop.Domain/{LONG}/One{f}.cs", source(f"One{f}", CLOCK, 1))
    passed["summary-too-large"] = case.failed("Too many findings to report. 7000 FC012 in 7000 files.")
    return passed


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--record", action="store_true")
    args = parser.parse_args()
    feed = core05.WORK / "feed"
    shutil.rmtree(feed, ignore_errors=True)
    core05.pack()
    (cli,) = [p for p in feed.glob("CH.Architecture.*.nupkg") if poc14d.PACKAGE not in p.name]
    version = cli.stem.removeprefix("CH.Architecture.")
    with TemporaryDirectory(prefix="large reports ") as tmp:
        root = Path(tmp)
        shutil.copytree(feed, root / "feed")
        tools, log = root / "tools", root / "reply-size"

        def new(name):
            return poc14d.Repository(root, name, root / "feed", tools, "cache")

        new("setup").run(
            ["dotnet", "tool", "install", "CH.Architecture", "--version", version, "--tool-path", str(tools)]
        )
        shim = tools / "dotnet"
        shim.write_text(SHIM.format(python=sys.executable, real=shutil.which("dotnet"), log=str(log), limit=LIMIT))
        shim.chmod(0o755)
        passed = cases(new, log)
    print(len(passed), "cases passed with", version)
    evidence = json.dumps(passed, indent=2, sort_keys=True, ensure_ascii=False) + "\n"
    if args.record:
        SNAPSHOT.write_text(evidence)
    require(SNAPSHOT.read_text() == evidence, "Unexpected change to evidence")


if __name__ == "__main__":
    main()
