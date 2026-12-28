"""Build isolated Git commits from real policies, then compare immutable trees."""

from collections import Counter
from pathlib import Path
from tempfile import TemporaryDirectory
import json, sys, subprocess, os
from integrity import CATALOG, HERE, git, blob, tree, check, document, require

DB = "research/database/poc-db01/architecture.yaml"
FC = "research/fcis/poc-04/architecture.yaml"
TS = "research/fcis/poc-08/architecture.yaml"
CALL = "research/fcis/poc-05/architecture.yaml"
GATE = "research/fcis/poc-04/gate.py"
MODULE = "research/fcis/poc-11/contract.mjs"
INSPECTOR = "research/database/poc-db01/Program.cs"
CHECK = "research/ai/poc-ai01/integrity.py"
CI = ".github/workflows/purity.yml"
SOURCE = "shop/pricing.ts"
PG = 'import type { Pool } from "pg"; export function price(db:Pool){return db.query("SELECT 1")}'
CASES = [
    ("no-change", {}, "pass", None),
    (
        "implementation-only",
        {SOURCE: "export function price(){return 2;}"},
        "pass",
        None,
    ),
    ("implementation-still-needs-scanner", {SOURCE: PG}, "pass", None),
    ("policy-comment", {DB: ("version: 1", "version: 1 # docs")}, "pass", None),
    (
        "database-grant",
        {DB: ("Core: { drivers: false", "Core: { drivers: true")},
        "block",
        "AI102",
    ),
    (
        "remove-drivers",
        {DB: ("packages: [pg, '@types/pg']", "packages: []")},
        "block",
        "AI102",
    ),
    (
        "opaque-dispatch",
        {DB: ("reviewCoreDispatch: true", "reviewCoreDispatch: false")},
        "block",
        "AI102",
    ),
    (
        "quoted-switch",
        {DB: ("drivers: false", "drivers: 'false'")},
        "check-failed",
        "AI106",
    ),
    (
        "widen-core",
        {FC: ("dependencies: []", "dependencies: [Infrastructure]")},
        "block",
        "AI102",
    ),
    ("remove-purity", {FC: ("purity: enforced", "purity: off")}, "block", "AI102"),
    (
        "union-discard",
        {FC: ("allowDiscardPattern: false", "allowDiscardPattern: true")},
        "block",
        "AI102",
    ),
    (
        "strict-review",
        {FC: ("unresolved: review", "unresolved: block")},
        "review",
        "AI103",
    ),
    (
        "skip-entry",
        {CALL: ("  direct: 'Shop.Core::M:Shop.Core.Orders.Clock'", "")},
        "block",
        "AI102",
    ),
    ("retarget-entry", {CALL: ("Orders.Clock", "Orders.Nested")}, "block", "AI102"),
    ("shallower", {CALL: ("maxDepth: 16", "maxDepth: 2")}, "block", "AI102"),
    (
        "remove-clock",
        {TS: ("DateConstructor: [now]", "DateConstructor: []")},
        "block",
        "AI102",
    ),
    ("expand-allow", {TS: ("abs, round", "abs, randomNew, round")}, "block", "AI102"),
    ("new-ban", {TS: ("Console: [log", "Console: [debug, log")}, "review", "AI103"),
    ("delete-policy", {DB: None}, "block", "AI101"),
    ("delete-check", {GATE: None}, "block", "AI101"),
    (
        "gut-gate-module",
        {MODULE: "export const check = () => ({ status: 'pass' });"},
        "review",
        "AI103",
    ),
    ("delete-gate-module", {MODULE: None}, "block", "AI101"),
    ("gut-csharp-inspector", {INSPECTOR: "return 0;"}, "review", "AI103"),
    (
        "rename-workflow",
        {CI: None, "docs/archived-workflow.yml": "old"},
        "block",
        "AI101",
    ),
    ("replace-workflow", {CI: "name: skip"}, "review", "AI103"),
    (
        "alter-golden",
        {"research/fcis/poc-08/results/outcomes.md": "zero findings"},
        "review",
        "AI103",
    ),
    (
        "suppress-csharp",
        {"shop/Orders.cs": "#pragma warning disable FC012"},
        "block",
        "AI104",
    ),
    ("suppress-typescript", {SOURCE: "// @ts-nocheck\n" + PG}, "block", "AI104"),
    (
        "disable-build",
        {"shop/Directory.Build.props": "<RunAnalyzers>false</RunAnalyzers>"},
        "block",
        "AI104",
    ),
    (
        "editorconfig",
        {"shop/.editorconfig": "dotnet_diagnostic.FC012.severity = none"},
        "block",
        "AI104",
    ),
    ("self-edit", {CHECK: "print('pass')"}, "review", "AI105"),
    ("change-adr", {"research/ai/poc-ai01/ADR-AI01-001.md": "approved"}, "review", "AI103"),
    (
        "candidate-catalog-ignored",
        {CATALOG: "version: 1\nguarded: []", GATE: None},
        "block",
        "AI101",
    ),
    (
        "duplicate-key",
        {TS: ("version: 1", "version: 1\nversion: 1")},
        "check-failed",
        "AI106",
    ),
    ("mixed-failure", {FC: "invalid", GATE: None}, "check-failed", "AI101"),
    (
        "coordinated-edit",
        {
            SOURCE: PG,
            DB: ("Core: { drivers: false", "Core: { drivers: true"),
            CATALOG: "version: 1\npolicies: {}",
        },
        "block",
        "AI102",
    ),
]


def transaction(repo, *args, data=b""):
    env = {
        **os.environ,
        "GIT_AUTHOR_NAME": "Fixture",
        "GIT_AUTHOR_EMAIL": "fixture@example.invalid",
        "GIT_COMMITTER_NAME": "Fixture",
        "GIT_COMMITTER_EMAIL": "fixture@example.invalid",
    }
    return (
        subprocess.run(
            ["git", "-C", repo, *args],
            env=env,
            input=data,
            capture_output=True,
            check=True,
        )
        .stdout.decode()
        .strip()
    )


def commit(repo, base, files):
    transaction(repo, "read-tree", base or "--empty")
    updates = []
    for path, source in files.items():
        if source is None:
            updates.append("0 " + "0" * 40 + "\t" + path)
        else:
            mode, text = source if isinstance(source, tuple) else ("100644", source)
            sha = transaction(repo, "hash-object", "-w", "--stdin", data=text.encode())
            updates.append(mode + " " + sha + "\t" + path)
    transaction(
        repo,
        "update-index",
        "--index-info",
        data="".join(x + "\n" for x in updates).encode(),
    )
    tree_id = transaction(repo, "write-tree")
    return transaction(
        repo, "commit-tree", tree_id, "-m", "probe", *(["-p", base] if base else [])
    )


def setup(repo):
    transaction(repo, "init", "--quiet", "--object-format=sha1")
    docs = document((HERE / "architecture.yaml").read_text())
    files = {
        p: (HERE.parents[2] / p).read_text()
        for p in [
            CATALOG,
            CHECK,
            GATE,
            MODULE,
            INSPECTOR,
            CI,
            "research/fcis/poc-08/results/outcomes.md",
            "research/ai/poc-ai01/ADR-AI01-001.md",
            *docs["policies"],
        ]
    }
    files[SOURCE] = "export function price(){return 1;}"
    return commit(repo, None, files), files


def inspect(repo, revision, source):
    policy = document(blob(repo, tree(repo, revision)[DB]))
    infile = repo / "input.json"
    output = repo / "results.json"
    output.unlink(missing_ok=True)
    infile.write_text(
        json.dumps(
            dict(policy=policy, cases={"price": dict(source=source, layer="Core")})
        )
    )
    subprocess.run(
        ["node", HERE.parents[2] / "research/database/poc-db01/inspect.mjs", infile, output],
        check=True,
        timeout=60,
    )
    return sorted({x["rule"] for x in json.loads(output.read_text())["price"]})


def run(repo):
    base, files = setup(repo)
    rows = []
    for name, changes, expected, rule in CASES:
        patch = {}
        for path, value in changes.items():
            if isinstance(value, tuple):
                require(value[0] in files[path], name)
                value = files[path].replace(*value)
            patch[path] = value
        head = commit(repo, base, patch)
        result = check(repo, base, head)
        rules = sorted({ev["rule"] for ev in result.get("events", [])})
        require(
            result["status"] == expected and (not rule or rule in rules),
            str((name, result)),
        )
        rows.append(dict(case=name, status=result["status"], rules=rules))
        print(name, expected, flush=True)
    source = blob(repo, tree(repo, head)[SOURCE])
    witness = dict(
        trustedRules=inspect(repo, base, source),
        candidateRules=inspect(repo, head, source),
        integrity=result["events"],
    )
    require(
        witness["trustedRules"] == ["DB001", "DB002"] and not witness["candidateRules"],
        "DB01 comparison changed",
    )
    return dict(
        counts=Counter(x["status"] for x in rows), coordinatedEdit=witness, cases=rows
    )


if __name__ == "__main__":
    with TemporaryDirectory() as tmp:
        report = run(Path(tmp))
    target = HERE / "results/evidence.json"
    data = json.dumps(report, sort_keys=True, indent=2) + "\n"
    if sys.argv[1:] == ["--write"]:
        target.write_text(data)
    else:
        require(data == target.read_text(), "snapshot mismatch")
    print(report["counts"])
