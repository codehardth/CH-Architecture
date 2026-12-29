"""Compare discovered declarations with the labels written beside each attribute."""
from collections import Counter
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
PROBE = HERE / "bin/Release/net10.0/Discovery.dll"
SNAPSHOT = HERE / "results/evidence.json"
STANDINGS = {"Contract", "Namesake", "Ambiguous", "UnsupportedTarget"}


def check(condition, why):
    if not condition:
        raise AssertionError(why)


def probe(path, code=0):
    result = subprocess.run(["dotnet", PROBE, path], capture_output=True, text=True, timeout=120)
    check(result.returncode == code, (result.returncode, result.stdout[-600:], result.stderr[-600:]))
    return json.loads(result.stdout) if result.stdout else result.stderr


def labels(root, case):
    """Every line without a label expects no declaration, so an extra finding fails too."""
    expected = Counter()
    for project in case["projects"]:
        if project.get("opaque"):
            continue
        for file in project["files"]:
            for number, line in enumerate((root / file).read_text().splitlines(), 1):
                words = line.rsplit("// ", 1)[1].split() if "// " in line else []
                if words and set(words) <= STANDINGS:
                    for word in words:
                        expected[file, number, word] += 1
    return expected


def compare(root, cases, results):
    check([c["name"] for c in cases] == [r["name"] for r in results], "missing case")
    totals = Counter()
    for case, result in zip(cases, results):
        check(result["complete"] and not result["problems"], result["problems"])
        actual = Counter((d["site"]["file"], d["site"]["line"], d["standing"]) for d in result["declarations"])
        expected = labels(root, case)
        check(expected, case["name"] + " has no labels")
        check(actual == expected, (case["name"], "missing", expected - actual, "extra", actual - expected))
        for d in result["declarations"]:
            check(d["site"]["column"] > 0 and "::" in d["member"], d)
            check((d["reason"] == "") == (d["standing"] == "Contract"), d)
        totals.update(d["standing"] for d in result["declarations"])
    return totals


def rejected(cases):
    """Broken configuration and unbound attributes must never look like an absence of contracts."""
    base = next(c for c in cases if c["name"] == "configured")
    changes = {
        "not found": dict(base, attributes=["MyCompany.Domain.Missing"]),
        "wrong assembly": dict(base, attributes=["MyCompany.Domain.PureAttribute, Other"]),
        "not an attribute": dict(base, attributes=["MyCompany.Domain.PureAttribute"], projects=[
            {"name": "MyCompany.Domain", "files": ["fixtures/MarkerNotAttribute.cs"]}]),
        "wildcard": dict(base, attributes=["MyCompany.*"]),
        "full identity": dict(base, attributes=["MyCompany.Domain.PureAttribute, MyCompany.Domain, Version=1.0.0.0"]),
        "empty": dict(base, attributes=[""]),
    }
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "fixtures").symlink_to(HERE / "fixtures")
        path = root / "cases.json"
        for name, case in changes.items():
            path.write_text(json.dumps([case]))
            result, = probe(path, 2)
            check(len(result["problems"]) == 1 and not result["complete"], (name, result["problems"]))
        # Without its reference the attribute does not bind, and the compilation stops the run.
        path.write_text(json.dumps([dict(base, projects=[dict(base["projects"][-1], references=[])])]))
        check("CS0246" in probe(path, 2), "unbound attribute was accepted")
    return len(changes) + 1


def main():
    cases = json.loads((HERE / "cases.json").read_text())
    results = probe(HERE / "cases.json")
    totals = compare(HERE, cases, results)
    # The comparison itself must notice a lost, moved or upgraded declaration.
    for change in ("lost", "moved", "upgraded"):
        broken = json.loads(json.dumps(results))
        rows = broken[0]["declarations"]
        if change == "lost":
            rows.pop()
        elif change == "moved":
            rows[0]["site"]["line"] += 1
        else:
            next(r for r in rows if r["standing"] == "Namesake").update(standing="Contract", reason="")
        try:
            compare(HERE, cases, broken)
        except AssertionError:
            continue
        raise AssertionError(change + " declaration was not noticed")
    count = rejected(cases)
    text = json.dumps(results, indent=1) + "\n"
    if sys.argv[1:] == ["--write"]:
        SNAPSHOT.write_text(text)
    check(SNAPSHOT.read_text() == text, "declarations differ from results/evidence.json")
    print(f"14R {len(cases)} cases, {sum(totals.values())} declarations {dict(totals)}, {count} rejected inputs")


if __name__ == "__main__":
    main()
