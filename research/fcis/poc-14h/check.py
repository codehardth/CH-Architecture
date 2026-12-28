"""Verify installed packages against independent case labels, including clean lines."""
import argparse
from collections import Counter
import json
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "core/poc-core05"))
import verify as cli
from verify import require


def measure(repo, env, profile):
    report = json.loads(cli.invoke(cli.CHECK, repo, env, 1))
    require(report["status"] == "block" and report["exit"] == 1, report)
    require(report["schema"] == "ch.architecture/1" and report["covered"] == ["FC012", "FC012U"]
            and "summary" not in report, "incomplete control report")
    labels, rows = {}, {}
    codes = {"block": "FC012", "review": "FC012U", "self": "FC012M" if profile == "pragmatic" else "FC012"}
    for file in (repo / cli.PRICE).parent.glob("*.cs"):
        for line, text in enumerate(file.read_text().splitlines(), 1):
            if "// " in text:
                truth, name = text.split("// ")[1].split()
                key = file.relative_to(repo).as_posix(), line
                require(name not in rows, name)
                labels[key] = name
                rows[name] = {"expected": sorted(codes[t] for t in truth.split("+") if t != "clean"), "actual": []}
    for d in report["diagnostics"]:
        key = d["file"], d["line"]
        require("count" not in d and key in labels and d["column"] > 0 and d["severity"] ==
                ("error" if d["id"] == "FC012" else "warning"), d)
        rows[labels[key]]["actual"].append(d["id"])
    counts = Counter()
    for row in rows.values():
        row["actual"].sort()
        truth, actual = row["expected"], row["actual"]
        if not truth:
            counts["clean"] += 1
            counts["falseAlerts"] += bool(actual)
        elif "FC012" in truth:
            counts["mustBlock"] += 1
            counts["missedBlocks"] += "FC012" not in actual
        else:
            counts["review"] += 1
            counts["silentReviews"] += not actual
        counts["exact"] += actual == truth
    return {"counts": counts, "cases": rows}


def run(root):
    shutil.copytree(cli.FEED, root / "feed")
    repo = cli.fixture(root)
    env = cli.environment(root)
    cli.invoke(cli.INSTALL, repo, env)
    cli.invoke(cli.INIT, repo, env)
    (repo / cli.PRICE).unlink()
    for suite in ("14i", "14j"):
        shutil.copyfile(HERE.parent / f"poc-{suite}/Cases.cs", (repo / cli.PRICE).with_name(suite + ".cs"))
    policy = repo / "architecture.yaml"
    default = policy.read_text()
    result = {}
    for profile in ("strict", "pragmatic"):
        policy.write_text(default + ("" if profile == "strict" else (HERE.parent / "poc-14b/pragmatic.yaml").read_text()))
        result[profile] = measure(repo, env, profile)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--feed", type=Path, required=True)
    parser.add_argument("--observe", type=Path, help="Measure a historical package without asserting the new verdicts")
    args = parser.parse_args()
    cli.use(args.feed)
    with TemporaryDirectory() as tmp:
        data = run(Path(tmp))
    if args.observe:
        args.observe.write_text(json.dumps(data, indent=2, sort_keys=True) + "\n")
    for name, item in data.items():
        print(name, item["counts"])
        if not args.observe:
            summary = json.loads((HERE / "results/controls.json").read_bytes())
            require(item["counts"] == summary["profiles"][name]["after14J"], item["counts"])
            require(len(item["cases"]) == 40 and item["counts"]["exact"] == 40,
                    {k: v for k, v in item["cases"].items() if v["expected"] != v["actual"]})
