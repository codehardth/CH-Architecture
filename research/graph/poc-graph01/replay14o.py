"""Check an existing 14O report locally. Only aggregate counts go to stdout."""
from collections import Counter
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
DLL = HERE / "bin/Release/net10.0/Graph.dll"


def run(*args, reject=False):
    result = subprocess.run(["dotnet", DLL, *args], cwd=HERE, capture_output=True, timeout=180)
    if reject:
        if result.returncode != 2 or result.stdout or not result.stderr:
            raise AssertionError("Expected a rejected input without partial output")
    elif result.returncode or result.stderr:
        raise AssertionError(result.stderr.decode()[:500])
    return result.stdout


def check(condition, description):
    if not condition:
        raise AssertionError(description)


def method(symbol):
    scope, name = symbol.split("/", 1)
    return dict(kind="Method", scope=scope, name=name)


def replay(path):
    report = json.loads(path.read_bytes())
    with TemporaryDirectory() as folder:
        snapshot = Path(folder) / "snapshot.json"
        snapshot.write_bytes(run("import", "14o", path, "replay", "local"))
        graph = json.loads(run("unpack", snapshot))
        check(graph == json.loads(snapshot.read_bytes())["graph"], "round trip")
        check(not graph["complete"] or report["complete"], "lost incomplete coverage")
        actual = set()
        for e in graph["edges"]:
            if e["relation"] == "DependsOn":
                continue
            a, b, o = e["from"], e["to"], e["origin"]
            target = b["name"] if b["kind"] == "Effect" else b["scope"] + "/" + b["name"]
            actual.add((a["scope"] + "/" + a["name"], target, o["file"], o["locator"], o["detail"]))
        expected = set()

        def record(call):
            site = call["site"]
            expected.add((call["caller"], call["target"], site["file"],
                          f"L{site['line']}:{site['column']}", site["member"]))

        for project in report["coverage"]:
            for call in project["crossCalls"] + project["effects"]:
                record(call)
        sources = {}
        for witness in report["paths"]:
            for call in witness["steps"][:-1]:
                # Only local calls can add sites beyond the two producer inventories.
                if call["target"].partition("/")[0] == call["caller"].partition("/")[0]:
                    record(call)
            sources.setdefault(witness["source"], set()).add(witness["target"])
        check(expected == actual, "call or effect evidence drift")
        if sources:
            queries = Path(folder) / "queries.json"
            queries.write_text(json.dumps([dict(start=method(name), pattern=["Calls+", "HasEffect"],
                                                maxDepth=64) for name in sources]))
            results = json.loads(run("query", snapshot, queries))["results"]
            check(len(results) == len(sources), "missing queries")
            for source, result in zip(sources, results):
                effects = {m["end"]["name"] for m in result["matches"] if not m["review"]}
                check(not result["truncated"] and sources[source] <= effects, "missing reachable effect")
        return dict(nodes=len(graph["nodes"]), edges=len(graph["edges"]), complete=graph["complete"],
                    relations=dict(Counter(e["relation"] for e in graph["edges"])),
                    paths=len(report["paths"]), starts=len(sources))


if __name__ == "__main__":
    print(json.dumps(replay(Path(sys.argv[1]).resolve()), indent=2))
