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

# Written by hand from the fixtures. A right standing on the wrong member would send 14S to another body.
MEMBERS = {
    "default": """
        method M:Shop.Prices.Short(System.Int32) | method M:Shop.Prices.Long(System.Int32)
        method M:Shop.Prices.Qualified(System.Int32) | method M:Shop.Prices.Rooted(System.Int32)
        method M:Shop.Prices.Alias(System.Int32) | method M:Shop.Prices.GlobalAlias(System.Int32)
        method M:Shop.Prices.Specifier(System.Int32) | method M:Shop.Prices.Second(System.Int32)
        method M:Shop.Prices.Generic``1(``0) | method M:Shop.Prices.Extension(System.String)
        method M:Shop.Prices.Split(System.Int32) | method M:Shop.Prices.Both(System.Int32)
        property M:Shop.Prices.get_Property | property M:Shop.Prices.get_Explicit | getter M:Shop.Prices.get_Accessor
        local function M:Shop.Prices.Outer(System.Int32)/Inner | constructor M:Shop.Marked.#ctor
        constructor M:Shop.Primary.#ctor(System.Int32) | constructor M:Shop.Positional.#ctor(System.Int32)
        method M:Shop.IRule.Apply(System.Int32) | property M:Shop.Members.get_Item(System.Int32)
        method M:Shop.Members.op_Addition(Shop.Members,Shop.Members)
        method M:Shop.Members.op_Explicit(Shop.Members)~System.Int32""",
    "configured": """
        method M:Shop.Custom.Tool(System.Int32) | method M:Shop.Custom.Domain(System.Int32)
        method M:Shop.Custom.Framework(System.Int32) | property M:Shop.Line.get_Units | property M:Shop.Position.get_Units""",
}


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
        if case["name"] in MEMBERS:
            members = Counter(d["target"] + " " + d["member"].removeprefix("Shop::").split("@")[0]
                              for d in result["declarations"] if d["standing"] == "Contract")
            wanted = Counter(" ".join(m.split()) for row in MEMBERS[case["name"]].strip().splitlines() for m in row.split(" | "))
            check(members == wanted, (case["name"], "missing", wanted - members, "extra", members - wanted))
        totals.update(d["standing"] for d in result["declarations"])
    return totals


def rejected(cases):
    """Broken configuration and unbound attributes must never look like an absence of contracts."""
    base = next(c for c in cases if c["name"] == "configured")
    duplicate = {"name": "Shop", "files": ["fixtures/FileLocalA.cs", "fixtures/FileLocalB.cs"]}
    changes = {
        "MyCompany.Domain.Missing: not found": ["MyCompany.Domain.Missing"],
        "MyCompany.Domain.PureAttribute, Other: not found": ["MyCompany.Domain.PureAttribute, Other"],
        "MyCompany.Domain.PureAttribute: not an attribute": ["MyCompany.Domain.PureAttribute"],
        "MyCompany.*: malformed": ["MyCompany.*"],
        "My Company.PureAttribute: malformed": ["My Company.PureAttribute"],
        "MyCompany.Domain+PureAttribute: malformed": ["MyCompany.Domain+PureAttribute"],
        "MyCompany.Domain.PureAttribute, Version=1.0.0.0: malformed": ["MyCompany.Domain.PureAttribute, Version=1.0.0.0"],
        "MyCompany.Domain.PureAttribute, A, B: malformed": ["MyCompany.Domain.PureAttribute, A, B"],
        ": malformed": [""],
        "Shop::M:Local.F(System.Int32): more than one member has this id": [],
        "Shop: more than one project has this assembly name": [],
    }
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        (root / "fixtures").symlink_to(HERE / "fixtures")
        path = root / "cases.json"
        for problem, attributes in changes.items():
            projects = base["projects"]
            if "not an attribute" in problem:
                projects = [{"name": "MyCompany.Domain", "files": ["fixtures/MarkerNotAttribute.cs"]}]
            elif "more than one member" in problem:
                projects = [duplicate]
            elif "more than one project" in problem:
                projects = [{"name": name, "assemblyName": "Shop", "files": ["fixtures/Usings.cs"]} for name in ("A", "B")]
            path.write_text(json.dumps([dict(base, attributes=attributes, projects=projects)]))
            result, = probe(path, 2)
            check(result["problems"] == [problem] and not result["complete"], (problem, result["problems"]))
        # Without its reference the attribute does not bind, and the compilation stops the run.
        path.write_text(json.dumps([dict(base, projects=[dict(base["projects"][-1], references=[])])]))
        check("CS0246" in probe(path, 2), "unbound attribute was accepted")
    return len(changes) + 1


def frameworks():
    """Only the reference pack is compiled against here. Check the other identities as a table."""
    good = {"System.Diagnostics.Contracts": "b03f5f7f11d50a3a", "System.Private.CoreLib": "7cec85d7bea7798e",
            "netstandard": "cc7b13ffcd2ddd51", "mscorlib": "b77a5c561934e089"}
    rows = [(n, t, "metadata", "true") for n, t in good.items()] + [
        ("mscorlib", "", "metadata", "false"), ("mscorlib", "b03f5f7f11d50a3a", "metadata", "false"),
        ("mscorlib", good["mscorlib"], "source", "false"), ("Shop", good["mscorlib"], "metadata", "false")]
    for name, token, origin, expected in rows:
        output = subprocess.check_output(["dotnet", PROBE, "--framework", name, token, origin], text=True, timeout=60)
        check(output.strip() == expected, (name, token, origin, output))


def main():
    cases = json.loads((HERE / "cases.json").read_text())
    results = probe(HERE / "cases.json")
    totals = compare(HERE, cases, results)
    # The comparison itself must notice a lost, moved or upgraded declaration.
    for change in ("lost", "moved", "misattached", "upgraded"):
        broken = json.loads(json.dumps(results))
        rows = broken[0]["declarations"]
        if change == "lost":
            rows.pop()
        elif change == "moved":
            rows[0]["site"]["line"] += 1
        elif change == "misattached":
            rows[0]["member"] = rows[1]["member"]
        else:
            next(r for r in rows if r["standing"] == "Namesake").update(standing="Contract", reason="")
        try:
            compare(HERE, cases, broken)
        except AssertionError:
            continue
        raise AssertionError(change + " declaration was not noticed")
    count = rejected(cases)
    frameworks()
    text = json.dumps(results, indent=1) + "\n"
    if sys.argv[1:] == ["--write"]:
        SNAPSHOT.write_text(text)
    check(SNAPSHOT.read_text() == text, "declarations differ from results/evidence.json")
    print(f"14R {len(cases)} cases, {sum(totals.values())} declarations {dict(totals)}, {count} rejected inputs")


if __name__ == "__main__":
    main()
