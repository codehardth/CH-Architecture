"""Run both policies with exactly the same installed analyzer and source bytes."""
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
from totals import totals

STRICT = (HERE / "strict.yaml").read_text()
PRAGMATIC = (HERE / "pragmatic.yaml").read_text()
CASES = (HERE / "Cases.cs").read_text()


BUILD = ["dotnet", "build", cli.CORE, "-c", "Release", "-p:UseSharedCompilation=false"]


def native_builds(repo, env, source, manifest, base):
    """An ordinary build informs under Pragmatic and still fails under Strict. The scan sees every error."""
    builds = {}

    def build(name, policy, exit):
        manifest.write_text(base + policy)
        output = cli.invoke(BUILD, repo, env, exit)
        require(("error FC012" in output) == (exit == 1), (name, output[-1500:]))
        builds[name] = exit

    flow = "purity: {profile: 'pragmatic', entities: [Shop.Order]}\n"
    build("default", "", 1)
    build("strict", STRICT, 1)
    build("commented", STRICT + "# profile: pragmatic\n", 1)
    build("pragmatic", PRAGMATIC, 0)
    build("pragmatic-flow", flow, 0)
    # FC012U is promoted here, and the fixture's own compiler warnings would be too.
    source.write_text("""namespace Shop;
public class Order { int n; public int Add() => ++n; public int Call(System.Func<int> f) => f(); }
""")
    props = repo / "Directory.Build.props"
    props.write_text(
        "<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>")
    build("strict-warnings-as-errors", STRICT, 1)
    build("pragmatic-warnings-as-errors", PRAGMATIC, 0)
    props.unlink()
    # A project cannot carry the informational severity into the scan.
    targets = repo / "Directory.Build.targets"
    targets.write_text("<Project><PropertyGroup><ChArchAdvisory>true</ChArchAdvisory></PropertyGroup></Project>")
    cli.scan(repo, env, "check-failed", "AR006")
    targets.unlink()
    return builds


def entity_names(repo, env, source, manifest, base):
    """A name that matches no eligible class is reported at its line in the policy."""
    source.write_text("""namespace Shop;
public class Order { int n; public void Add() => n++; }
public struct Price { int n; }
public class Box<T> { public class Inner { } }
""")
    policy = "purity:\n  profile: pragmatic\n  entities:\n"
    first = len((base + policy).splitlines()) + 1
    names = ["Shop.Oder", "Shop.Order", "Shop.Price", "Shop.Box", "System.String"]
    manifest.write_text(base + policy + "".join(f"    - {n}\n" for n in names))
    report = json.loads(cli.invoke(cli.CHECK, repo, env, 3))
    unknown = {d["line"] - first: d for d in report["diagnostics"] if d["id"] == "SPEC007"}
    require(sorted(unknown) == [0, 2, 3, 4], report)
    for index, d in unknown.items():
        require(d["file"] == "architecture.yaml" and d["column"] == 7
                and d["severity"] == "warning"
                and d["message"].startswith(names[index] + " has no effect"), d)
    require([d["id"] for d in report["diagnostics"] if d["id"] != "SPEC007"] == ["FC012M"], report)
    # The mistake must stay visible when nothing else is wrong, and it follows the unresolved setting.
    source.write_text("namespace Shop; public class Order { }")
    manifest.write_text(base + PRAGMATIC.replace("Shop.Order", "Shop.Oder"))
    cli.scan(repo, env, "review", "SPEC007")
    manifest.write_text(base.replace("unresolved: review", "unresolved: block")
                        + PRAGMATIC.replace("Shop.Order", "Shop.Oder"))
    cli.scan(repo, env, "block", "SPEC007")
    return [names[i] for i in sorted(unknown)]


def compare(root):
    shutil.copytree(cli.FEED, root / "feed")
    repo = cli.fixture(root)
    env = cli.environment(root)
    cli.invoke(cli.INSTALL, repo, env)
    cli.invoke(cli.INIT, repo, env)
    source = repo / cli.PRICE
    manifest = repo / "architecture.yaml"
    base = manifest.read_text() + "acceptedGenerators: [Vogen]\n"
    source.write_text(CASES)
    reports = []
    for profile in [STRICT, PRAGMATIC]:
        manifest.write_text(base + profile)
        report = json.loads(cli.invoke(cli.CHECK, repo, env, 1))
        require(report["status"] == "block" and report["exit"] == 1, report)
        require(source.read_text() == CASES, "source changed")
        reports.append(report)
    strict, pragmatic = reports
    native = {"profile": "pragmatic", "scanBuildExit": 1}
    require("purity" not in strict and pragmatic["purity"] == native, reports)
    expected = {}
    for number, line in enumerate(CASES.splitlines(), 1):
        if "// " in line:
            labels, case = line.split("// ")[1].split()
            expected[number] = (labels.split("+"), case)
    evidence = {"fixture": "Cases.cs", "cases": {}, "profiles": totals(strict, pragmatic)}
    for name, report in zip(("strict", "pragmatic"), reports):
        codes = {"block": "FC012", "review": "FC012U",
                 "self": "FC012M" if name == "pragmatic" else "FC012"}
        rows = report["diagnostics"]
        for d in rows:
            require(d["line"] in expected and d["file"] == cli.PRICE and d["column"] > 0, d)
            require(d["severity"] == ("error" if d["id"] == "FC012" else "warning"), d)
        for number, (labels, case) in expected.items():
            ids = sorted(d["id"] for d in rows if d["line"] == number)
            require(ids == sorted(codes[key] for key in labels if key != "clean"), (case, ids))
            evidence["cases"].setdefault(case, {})[name] = ids
    # Each changed finding must correspond to the original FC012 at the same column.
    def location(d):
        return d["file"], d["line"], d["column"]
    require(Counter(map(location, strict["diagnostics"])) ==
            Counter(map(location, pragmatic["diagnostics"])), "location drift")
    for d in pragmatic["diagnostics"]:
        if d["id"] == "FC012M":
            require(d["selfType"] == "Shop.Order", d)
            require(any(location(s) == location(d) and s["message"].startswith("Non-local write")
                        for s in strict["diagnostics"]), d)
        else:
            require(d in strict["diagnostics"], d)

    evidence["nativeBuildExits"] = native_builds(repo, env, source, manifest, base)
    source.write_text("namespace Shop; public class Order { int n; public void Add() => n++; }")
    for policy in ("", STRICT):
        manifest.write_text(base + policy)
        cli.scan(repo, env, "block", "FC012")
    manifest.write_text(base + PRAGMATIC.replace("Shop.Order", "Other.Order"))
    other = json.loads(cli.invoke(cli.CHECK, repo, env, 1))
    require([d["id"] for d in other["diagnostics"]] == ["SPEC007", "FC012"], other)
    manifest.write_text(base + PRAGMATIC)
    review = cli.scan(repo, env, "review", "FC012M")
    require(review["purity"] == native, review)
    sarif = json.loads(cli.invoke([*cli.CHECK[:-1], "sarif"], repo, env, 3))["runs"][0]
    require(sarif["properties"]["purity"] == native and
            sarif["results"][0]["ruleId"] == "FC012M" and
            sarif["results"][0]["level"] == "warning", sarif)
    manifest.write_text(base.replace("unresolved: review", "unresolved: block") + PRAGMATIC)
    cli.scan(repo, env, "block", "FC012M")
    evidence["selfOnly"] = {"status": review["status"], "exit": review["exit"], **review["purity"]}

    manifest.write_text(base + PRAGMATIC)
    source.write_text("namespace Shop;\n" + cli.ENTITY.replace("Item", "Order"))
    clean = cli.scan(repo, env, "pass")
    require(clean["purity"]["scanBuildExit"] == 0, clean)
    source.write_text("namespace Shop; public class Order { int n; public void Add() => n++ }")
    cli.scan(repo, env, "check-failed", "AR006")
    invalid = [
        ("{profile: loose}", "SPEC004"),
        ("{profile: strict, entities: [Shop.Order]}", "SPEC004"),
        ("{profile: pragmatic}", "SPEC003"),
        ("{profile: pragmatic, entities: []}", "SPEC004"),
        ("{profile: pragmatic, entities: ['Shop.*']}", "SPEC004"),
        ("{profile: pragmatic, entities: [Shop.Order, Shop.Order]}", "SPEC006"),
        ("{profile: pragmatic, entities: [Shop.Order], argumentMutation: allow}", "SPEC003"),
    ]
    for policy, error in invalid:
        manifest.write_text(base + "purity: " + policy + "\n")
        cli.scan(repo, env, "check-failed", error)
    evidence["invalidPoliciesRejected"] = len(invalid)
    evidence["unknownEntities"] = entity_names(repo, env, source, manifest, base)
    return evidence


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--feed", type=Path, help="Use packages built elsewhere")
    source.add_argument("--record", action="store_true")
    args = parser.parse_args()
    if args.feed:
        cli.use(args.feed)
    else:
        cli.pack()
    with TemporaryDirectory() as tmp:
        evidence = compare(Path(tmp))
    snapshot = HERE / "results/evidence.json"
    if args.record:
        snapshot.write_text(json.dumps(evidence, indent=2, sort_keys=True) + "\n")
    require(json.loads(snapshot.read_text()) == evidence, "profile comparison changed")
    print(len(evidence["cases"]), "cases passed", evidence["profiles"], evidence["selfOnly"])
