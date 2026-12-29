"""Compare each contract with the label written beside it, then with the recorded evidence."""
from collections import Counter
import json
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
PROBE = HERE / "bin/Release/net10.0/Pure.dll"
SNAPSHOT = HERE / "results/evidence.json"
LABEL = re.compile(r"\[Pure\].*// (Verified|Violation|Unverified)((?: \S+)*)$")
REASONS = {"reference never runs": ("FC012", "FC012U"), "lambda never runs": ("FC012U",),
           "lambda followed at its call": ("FC012U",), "every caller passes a known target": ("FC012U",)}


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
                    expected[file, number] = match[1], match[2].split()
    return expected, marks


def compare(root, projects, data):
    expected, marks = labels(root, projects)
    rows = {(c["declared"]["file"], c["declared"]["line"]): c for c in data["contracts"]}
    check(len(rows) == len(data["contracts"]) and rows.keys() == expected.keys(), rows.keys() ^ expected.keys())
    policy = {(d["id"], d["detail"], json.dumps(d["site"])) for d in data["diagnostics"]}
    text = {}
    wrong = []
    for at, (verdict, tokens) in expected.items():
        row = rows[at]
        wanted = [verdict, *tokens]
        if verdict == "Violation":
            category, _, site = next(t for t in tokens if "@" in t).partition("@")
            target = at if site == "here" else marks[site]
            wanted = [t for t in wanted if "@" not in t] + [f"{category}@{target}"]
        found = [row["verdict"]] + ["gap"] * any(not d["id"] for d in row["open"])
        found += [d["id"] for d in row["open"] if d["id"]] + ["~" + d["id"] for d in row["setAside"]]
        if len(row["effects"]) > 1:
            found.append(f"+{len(row['effects'])}")
        if row["effects"]:
            first = row["effects"][0]
            end = first["path"][-1]["site"]
            found += [s["kind"].replace(" ", "-") + ":" + name(s["member"]) for s in first["path"][1:-1]]
            found.append(f"{first['category']}@{(end['file'], end['line'])}")
        # Steps keep their order. Diagnostics are a multiset.
        if sorted(found) != sorted(wanted) or [t for t in found if ":" in t and "@" not in t] != [t for t in wanted if ":" in t and "@" not in t]:
            wrong.append((row["member"], "wanted", wanted, "found", found, [(d["id"], d["detail"][:70]) for d in row["open"]]))
        check((row["verdict"] == "Violation") == bool(row["effects"]), row)
        check(row["verdict"] != "Verified" or not row["open"], row)
        for d in row["setAside"]:
            check(d["id"] in REASONS.get(d["reason"], ()) and ("lambda" in d["reason"]) == (d["detail"] == "Deferred lambda body"), d)
        for effect in row["effects"]:
            path = effect["path"]
            check(path[0]["site"] == row["declared"] and path[0]["kind"] == "contract", effect)
            check(any(d == "FC012" and s == json.dumps(path[-1]["site"]) for d, _, s in policy), ("effect without FC012", effect))
            for step in path[1:-1]:
                # Every step must point at source that names the member it claims to call.
                site = step["site"]
                file = text.setdefault(site["file"], (root / site["file"]).read_text().splitlines() if (root / site["file"]).is_file() else [])
                line = file[site["line"] - 1][site["column"] - 1:] if len(file) >= site["line"] else ""
                shown = {"delegate": r"\w+\(", "lambda": r"[\w(].*=>",
                         # Nothing in the source names an implicit base call. It points at the constructor.
                         "base": r".*\w+\(.*\)"}.get(step["kind"], r".*\b" + re.escape(name(step["member"])) + r"\b")
                check(re.match(shown, line), ("step does not match its source", step, line))
    check(not wrong, "\n".join(map(str, wrong)))
    return Counter(c["verdict"] for c in data["contracts"])


def name(member):
    return re.sub(r"[(<].*", "", member).split(".")[-1]


def nested():
    """Recursion in the shared index would overflow the stack. Refuse before it starts, and allow ordinary depth."""
    with TemporaryDirectory() as tmp:
        path = Path(tmp) / "solution.json"
        path.write_text(json.dumps({"attributes": [], "projects": [{"name": "Deep", "files": ["Deep.cs"]}]}))
        for terms, code in ((500, 0), (6000, 2)):
            (Path(tmp) / "Deep.cs").write_text("public static class Deep { [System.Diagnostics.Contracts.Pure] public static int Sum(int x) => "
                                               + "+".join(["x"] * terms) + "; }")
            result = probe(path, code)
            check(result["contracts"][0]["verdict"] == "Verified" if code == 0 else "nested more than" in result, result)
        # Depth also adds up across calls. That ends in a verdict with a gap.
        body = lambda i: f"M{i + 1}(x)" if i < 9 else "x"
        (Path(tmp) / "Deep.cs").write_text("public static class Deep {\n[System.Diagnostics.Contracts.Pure]\n" + "\n".join(
            f"public static int M{i}(int x) => {body(i)}" + "+x" * 900 + ";" for i in range(10)) + "}")
        row, = probe(path)["contracts"]
        check(row["verdict"] == "Unverified" and {d["detail"] for d in row["open"]} == {"not followed: nesting"}, row)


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

    def excuse(copy):
        row = next(c for c in copy["contracts"] if c["verdict"] == "Unverified" and len([d for d in c["open"] if d["id"]]) > 1)
        gap = next(d for d in row["open"] if d["id"])
        row["open"].remove(gap)
        row["setAside"].append(dict(id=gap["id"], detail=gap["detail"], site=gap["site"], reason="reference never runs"))

    def rename(copy):
        next(e for c in copy["contracts"] for e in c["effects"] if len(e["path"]) > 2)["path"][1]["member"] = "wrong"

    def relocate(copy):
        next(e for c in copy["contracts"] for e in c["effects"][1:] or c["effects"] if len(e["path"]) > 2)["path"][1]["site"] = \
            {"file": "nowhere", "line": 1, "column": 1}

    def reason(copy):
        next(c for c in copy["contracts"] if c["setAside"])["setAside"][0]["reason"] = "trust me"

    for change in (drop, trust, hide, excuse, reroute, rename, relocate, reason, lose):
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
    nested()
    text = json.dumps(data, indent=1, ensure_ascii=False) + "\n"
    if sys.argv[1:] == ["--write"]:
        SNAPSHOT.write_text(text)
    check(SNAPSHOT.read_text() == text, "contracts differ from results/evidence.json")
    print(f"14S {sum(totals.values())} contracts {dict(totals)}")


if __name__ == "__main__":
    main()
