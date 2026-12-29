"""Exercise the CLI and both existing graph producers without private inputs."""
from copy import deepcopy
import json
from pathlib import Path
import random
import subprocess
import sys
from tempfile import TemporaryDirectory

from replay14o import HERE, check, method, replay, run

RESEARCH = HERE.parent.parent
FIXTURE = HERE / "fixtures"
BILLING = FIXTURE / "billing.json"


def write(path, data):
    path.write_text(json.dumps(data))
    return path


def native(folder):
    original = json.loads(BILLING.read_bytes())
    data = folder / "input.json"
    saved = folder / "snapshot.json"
    baseline = run("pack", BILLING)
    saved.write_bytes(baseline)
    canonical = json.loads(run("unpack", saved))
    check(json.loads(baseline)["graph"] == canonical, "round trip")
    check(run("pack", write(data, canonical)) == baseline, "unstable snapshot")
    check(run("join", saved, saved) == baseline, "non-idempotent union")
    shuffled = deepcopy(original)
    for name in ("nodes", "edges"):
        shuffled[name] *= 2
        random.Random(19).shuffle(shuffled[name])
    check(run("pack", write(data, shuffled)) == baseline, "order or duplicate dependence")
    check(len(canonical["edges"]) == 16 and len(canonical["nodes"]) == 13, "lost evidence")
    results = json.loads(run("query", saved, FIXTURE / "queries.json"))["results"]
    expected = [
        [("Invoice", False, 2)], [],
        [("Line", False, 1), ("Line", True, 1)],
        [("io", True, 4), ("io", False, 5)], [],
        [("Log", False, 1), ("Charge", False, 2)],
        [("io", False, 3), ("io", True, 4)],
        [("PostCharge", True, 2), ("Log", True, 2), ("Charge", False, 2),
         ("Charge", True, 3), ("PostCharge", False, 3), ("Log", False, 3)], []
    ]
    summary = []
    for i, (row, want) in enumerate(zip(results, expected, strict=True)):
        got = [(x["end"]["name"], x["review"], len(x["path"])) for x in row["matches"]]
        check(got == want and row["truncated"] == (i == 4), (i, got))
        for match in row["matches"]:
            check(all(e in original["edges"] for e in match["path"]), "invented origin")
        summary.append(dict(pattern=row["query"]["pattern"], matches=got, truncated=row["truncated"]))
    check([m["end"]["scope"] for m in results[2]["matches"]] == ["Billing", "Orders"], "scope collision")
    check([e["origin"]["locator"] for e in results[3]["matches"][1]["path"]] ==
          ["L8:1", "L9:1", "L10:1", "L11:1", "L13:1"], "unstable path or wrong event chain")
    return summary


def rejection(folder):
    data, snapshot = folder / "invalid.json", folder / "snapshot.json"
    original = json.loads(BILLING.read_bytes())
    cases = []

    def invalid(name, cmd, value, *prefix):
        run(cmd, *prefix, write(data, value), reject=True)
        cases.append(name)

    for name, path, value in [
        ("dangling", ("edges", 0, "to", "name"), "missing"),
        ("shape", ("edges", 0, "relation"), "Handles"),
        ("enum", ("edges", 0, "relation"), "owns"),
        ("numeric", ("nodes", 0, "kind"), 0),
        ("missing-node", ("nodes", 0), None),
        ("missing-origin", ("edges", 0, "origin"), None),
        ("scope", ("nodes", 0, "scope"), ""),
        ("location", ("edges", 0, "origin", "locator"), "L0:5"),
        ("absolute", ("edges", 0, "origin", "file"), "/home/code.cs"),
        ("escape", ("edges", 0, "origin", "file"), "../secret"),
        ("empty-revision", ("revision",), ""),
        ("unknown-field", ("extra",), 1),
    ]:
        item = deepcopy(original)
        parent = item
        for part in path[:-1]:
            parent = parent[part]
        parent[path[-1]] = value
        invalid(name, "pack", item)
    data.write_text('{"complete":true,' + BILLING.read_text()[1:])
    run("pack", data, reject=True)
    cases.append("duplicate-key")
    for name in ("schema", "checksum", "tamper", "edge-order"):
        changed = json.loads(snapshot.read_bytes())
        if name == "schema":
            changed["schema"] = "ch.architecture.graph/2"
        elif name == "checksum":
            changed["sha256"] = "0" * 64
        elif name == "tamper":
            changed["graph"]["complete"] = False
        else:
            changed["graph"]["edges"].reverse()
        invalid(name, "unpack", changed)
    for key in ("dataset", "revision"):
        alternate = run("pack", write(data, original | {key: "different"}))
        data.write_bytes(alternate)
        run("join", snapshot, data, reject=True)
        cases.append("wrong-" + key)
    query = json.loads((FIXTURE / "queries.json").read_bytes())[0]
    for patch in (dict(pattern=[]), dict(pattern=["Calls*"]), dict(pattern=["<+"]),
                  dict(start=method("Wrong/Unknown")), dict(maxDepth=0), dict(maxDepth=129)):
        invalid(str(patch), "query", [query | patch], snapshot)
    return len(cases)


def dispatch(folder):
    # Feed Roslyn two synthetic assemblies. Only the static entry has a 14O witness.
    def project(name, source, refs):
        path = folder / (name + ".cs")
        path.write_text(source)
        return dict(name=name, layer=name, evaluated=True, restore="ok", build=True, references=refs,
                    files=[str(path)], binaries=[], defines="", imports=[], output="Library", codes=[])

    lib = project("Lib", """
        public class Base { public virtual int Read() => System.DateTime.UtcNow.Day; }
        public sealed class Derived : Base { public override int Read() => 1; }
        public static class Clock {
            public static int Read() => Today();
            static int Today() => System.DateTime.UtcNow.Day;
        }""", [])
    app = project("App", """
        public static class Entry {
            public static int Virtual() => ((Base)new Derived()).Read();
            public static int Direct() => Clock.Read();
        }""", ["Lib"])
    manifest = write(folder / "dispatch.json", dict(root=str(folder), solutionRestore=0, projects=[lib, app]))
    producer = RESEARCH / "fcis/poc-14k/bin/Release/net10.0/Probe.dll"
    data = json.loads(subprocess.check_output(["dotnet", producer, manifest], timeout=180))
    check([p["source"] for p in data["paths"]] == ["App/M:Entry.Direct"], "dispatch fixture drift")
    query = write(folder / "dispatch-query.json", [
        dict(start=method("App/M:Entry." + name), pattern=["Calls+", "HasEffect"], maxDepth=3)
        for name in ("Virtual", "Direct")])
    source, snapshot = folder / "report.json", folder / "dispatch-snapshot.json"
    for legacy in (False, True):
        if legacy:
            for row in data["coverage"]:
                for call in row["crossCalls"] + row["effects"]:
                    del call["traversable"]
            for path in data["paths"]:
                for call in path["steps"]:
                    del call["traversable"]
        snapshot.write_bytes(run("import", "14o", write(source, data), "controls", "v1"))
        virtual, direct = json.loads(run("query", snapshot, query))["results"]
        uncertain, = virtual["matches"]
        observed, = direct["matches"]
        check(uncertain["review"] and uncertain["path"][0]["origin"]["status"] == "Unresolved",
              "virtual dispatch promoted to an observed path")
        check(not observed["review"] and len(observed["path"]) == 3, "lost intra-project step")


def isolated_entity(folder):
    root = folder / "standalone"
    root.mkdir()
    (root / "Billing.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk" />')
    (root / "Invoice.cs").write_text("namespace Sales; public class Invoice { public int Id { get; set; } }")
    producer = RESEARCH / "ddd/poc-ddd01/bin/Release/net10.0/Discovery.dll"
    report = folder / "standalone.json"
    report.write_bytes(subprocess.check_output(["dotnet", producer, root], timeout=180))
    check(json.loads(report.read_bytes())["ownership"] == [], "expected empty ownership")
    snapshot = folder / "isolated.json"
    snapshot.write_bytes(run("import", "ddd", report, "controls", "v1"))
    graph = json.loads(run("unpack", snapshot))
    node = dict(kind="Type", scope="Billing", name="Sales.Invoice")
    check(graph["nodes"] == [node] and not graph["edges"] and not graph["complete"], "lost isolated type")
    query = write(folder / "isolated-query.json", [dict(start=node, pattern=["Owns"], maxDepth=1)])
    check(not json.loads(run("query", snapshot, query))["results"][0]["matches"], "invented ownership")


def producers(folder, calls, ownership):
    result = replay(calls)
    check(result["complete"] and result["paths"] == 5, "14O fixture drift")
    check(result["relations"] == {"Calls": 17, "HasEffect": 4, "DependsOn": 2}, "14O inventory")
    merged = folder / "both.json"
    a, b = folder / "a.json", folder / "b.json"
    a.write_bytes(run("import", "14o", calls, "controls", "v1"))
    b.write_bytes(run("import", "ddd", ownership, "controls", "v1"))
    merged.write_bytes(run("join", a, b))
    check(merged.read_bytes() == run("join", b, a), "merge order")
    queries = [
        dict(start=dict(kind="Type", scope="Domain", name="Sales.Order"), pattern=["Owns"], maxDepth=1),
        dict(start=method("Application/M:Shop.Handler.HiddenClock"), pattern=["Calls+", "HasEffect"], maxDepth=3),
        dict(start=method("Application/M:Shop.Handler.Pure"), pattern=["Calls+", "HasEffect"], maxDepth=3),
        dict(start=dict(kind="Project", scope="solution", name="Application"), pattern=["DependsOn+"], maxDepth=2)
    ]
    probe = folder / "query.json"
    answer = json.loads(run("query", merged, write(probe, queries)))
    check(not answer["complete"], "partial source became complete")
    owns, clock, pure, refs = answer["results"]
    child, = owns["matches"]
    check(child["review"] and child["end"]["name"] == "Sales.Line", "proposal became approval")
    match, = clock["matches"]
    check(match["end"]["name"] == "clock" and len(match["path"]) == 3 and
          not pure["matches"], "effect reachability")
    check([m["end"]["name"] for m in refs["matches"]] == ["Adapter", "Domain"], "dependencies")
    ddd = json.loads(ownership.read_bytes())
    ddd["ownership"][0]["role"] = "Unresolved"
    b.write_bytes(run("import", "ddd", write(probe, ddd), "controls", "v1"))
    graph = json.loads(b.read_bytes())["graph"]
    check(graph["edges"] and all(e["origin"]["status"] == "Unresolved" for e in graph["edges"]),
          "unknown ownership lost")
    ddd["ownership"][0]["evidence"][0]["link"]["child"] = "Domain/Unknown"
    run("import", "ddd", write(probe, ddd), "controls", "v1", reject=True)
    partial = json.loads(calls.read_bytes())
    partial["coverage"][0]["unbound"] += 1
    snapshot = run("import", "14o", write(probe, partial), "controls", "v1")
    check(not json.loads(snapshot)["graph"]["complete"], "unbound invocation hidden")
    unanchored = json.loads(calls.read_bytes())
    unanchored["paths"][0]["steps"][-1]["site"]["line"] += 1
    run("import", "14o", write(probe, unanchored), "controls", "v1", reject=True)
    broken = json.loads(calls.read_bytes())
    broken["paths"][0]["source"] = "Domain/Unknown"
    run("import", "14o", write(probe, broken), "controls", "v1", reject=True)
    drift = json.loads(calls.read_bytes())
    clock_path = next(p for p in drift["paths"] if p["source"].endswith(".HiddenClock"))
    clock_path["steps"][1]["site"]["line"] += 1
    run("import", "14o", write(probe, drift), "controls", "v1", reject=True)
    return {"14o": result, "ownershipEvidence": len(graph["edges"]), "joinedComplete": answer["complete"]}


def generate(folder):
    fc = RESEARCH / "fcis"
    ddd = RESEARCH / "ddd"
    capture = folder / "capture"
    subprocess.run([sys.executable, "-B", fc / "poc-14o/solution.py",
                    fc / "poc-14k/fixtures/Study.sln", capture], cwd=HERE, check=True, timeout=300)
    calls = folder / "calls.json"
    ownership = folder / "ownership.json"
    for output, cli, source in [
        (calls, fc / "poc-14k/bin/Release/net10.0/Probe.dll", capture / "manifest.json"),
        (ownership, ddd / "poc-ddd01/bin/Release/net10.0/Discovery.dll", ddd / "poc-ddd07/fixtures")
    ]:
        with output.open("wb") as stream:
            subprocess.run(["dotnet", cli, source], cwd=HERE, stdout=stream, check=True, timeout=180)
    return calls, ownership


if __name__ == "__main__":
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        dispatch(folder)
        isolated_entity(folder)
        evidence = dict(patterns=native(folder), rejected=rejection(folder),
                        producers=producers(folder, *generate(folder)))
    output = HERE / "results/evidence.json"
    rendered = json.dumps(evidence, indent=2) + "\n"
    if sys.argv[1:] == ["--write"]:
        output.write_text(rendered)
    check(output.read_text() == rendered, "graph regression")
    print("GRAPH01–03 passed", evidence["rejected"], "invalid document/query checks", evidence["producers"])
