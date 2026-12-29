"""Compare each contract with the label written beside it, then with the recorded evidence."""
from collections import Counter
import json
from pathlib import Path
import re
import subprocess
import sys

HERE = Path(__file__).resolve().parent
PROBE = HERE / "bin/Release/net10.0/Pure.dll"
SNAPSHOT = HERE / "results/evidence.json"
LABEL = re.compile(r"\[Pure\].*// (Verified|Violation|Unverified)(?: (FC012U?(?:,FC012U?)*))?(?: ([a-z-]+)@([a-z-]+)(?: (.+))?)?$")


def check(condition, why):
    if not condition:
        raise AssertionError(why)


def probe(path, code=0):
    result = subprocess.run(["dotnet", PROBE, path], capture_output=True, text=True, timeout=120)
    check(result.returncode == code, (result.returncode, result.stdout[-600:], result.stderr[-900:]))
    return json.loads(result.stdout) if code == 0 else result.stderr


def labels(root, projects):
    expected, marks = {}, {}
    for project in projects:
        for file in project["files"]:
            for number, line in enumerate((root / file).read_text().splitlines(), 1):
                if mark := re.search(r"// @([a-z-]+)$", line):
                    marks[mark[1]] = file, number
                if "[Pure]" in line and not project.get("opaque"):
                    match = LABEL.search(line)
                    check(match, f"no label at {file}:{number}")
                    expected[file, number] = match.groups()
    return expected, marks


def compare(root, projects, data):
    expected, marks = labels(root, projects)
    rows = {(c["declared"]["file"], c["declared"]["line"]): c for c in data["contracts"]}
    check(len(rows) == len(data["contracts"]) and rows.keys() == expected.keys(), rows.keys() ^ expected.keys())
    policy = {(d["id"], d["detail"], json.dumps(d["site"])) for d in data["diagnostics"]}
    wrong = []
    for at, (verdict, ids, category, site, steps) in expected.items():
        row = rows[at]
        gaps = [d["id"] for d in row["open"] + row["setAside"] if d["id"]]
        # An effect is one FC012. The rest of the trace is either open or set aside with a reason.
        actual = sorted(gaps + ["FC012"] * len(row["effects"]))
        found = (row["verdict"], actual)
        wanted = (verdict, sorted(ids.split(",")) if ids else [])
        if category:
            first = row["effects"][0] if row["effects"] else {"category": None, "path": [{"site": {"file": "", "line": 0}, "kind": ""}]}
            end = first["path"][-1]["site"]
            found += first["category"], (end["file"], end["line"]), [s["kind"] for s in first["path"][1:-1]]
            wanted += category, at if site == "here" else marks[site], steps.split(",") if steps else []
        if found != wanted:
            wrong.append((row["member"], "wanted", wanted, "found", found, [(d["id"], d["detail"][:70]) for d in row["open"]]))
        check((row["verdict"] == "Violation") == bool(row["effects"]), row)
        check(row["verdict"] != "Verified" or not row["open"], row)
        for effect in row["effects"]:
            check(effect["path"][0]["site"] == row["declared"] and effect["path"][0]["kind"] == "contract", effect)
            check(any(d == "FC012" and s == json.dumps(effect["path"][-1]["site"]) for d, _, s in policy), ("effect without FC012", effect))
    check(not wrong, "\n".join(map(str, wrong)))
    return Counter(c["verdict"] for c in data["contracts"])


def controls(projects, data):
    """The comparison must notice each way in which a contract could look better than it is."""
    def drop(copy):
        next(c for c in copy["contracts"] if len(c["effects"]) == 1)["effects"].clear()

    def trust(copy):
        next(c for c in copy["contracts"] if c["verdict"] == "Unverified")["verdict"] = "Verified"

    def hide(copy):
        row = next(c for c in copy["contracts"] if len(c["open"]) > 1)
        row["open"].pop()

    def reroute(copy):
        path = next(e for c in copy["contracts"] for e in c["effects"] if len(e["path"]) > 2)["path"]
        path.pop(1)

    def lose(copy):
        copy["contracts"].pop()

    for change in (drop, trust, hide, reroute, lose):
        copy = json.loads(json.dumps(data))
        change(copy)
        try:
            compare(HERE, projects, copy)
        except AssertionError:
            continue
        raise AssertionError(change.__name__ + " was not noticed")


def main():
    solution = json.loads((HERE / "solution.json").read_text())
    data = probe(HERE / "solution.json")
    totals = compare(HERE, solution["projects"], data)
    controls(solution["projects"], data)
    text = json.dumps(data, indent=1, ensure_ascii=False) + "\n"
    if sys.argv[1:] == ["--write"]:
        SNAPSHOT.write_text(text)
    check(SNAPSHOT.read_text() == text, "contracts differ from results/evidence.json")
    print(f"14S {sum(totals.values())} contracts {dict(totals)}")


if __name__ == "__main__":
    main()
