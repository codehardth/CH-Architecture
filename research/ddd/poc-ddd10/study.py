"""One GRAPH01 dataset. Give each independent execution its own identity scope."""
import json
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
GRAPH = HERE.parents[1] / "graph/poc-graph01/bin/Release/net10.0/Graph.dll"
BILLING = HERE / "bin/Release/net10.0/Phase5.dll"


def check(condition, why):
    if not condition:
        raise AssertionError(why)


def cli(dll, *args, data=None):
    raw = subprocess.check_output(["dotnet", dll, *args], cwd=HERE, timeout=120,
                                  input=None if data is None else json.dumps(data).encode())
    return json.loads(raw)


def save(file, value):
    file.write_text(json.dumps(value, indent=2) + "\n")
    return file


class Trial:
    def __init__(self, scope):
        self.scope = scope
        self.nodes = {}
        self.edges = []
        self.queries = {}
        self.answers = {}

    def node(self, label):
        kind, name = label.split(":", 1)
        return self.nodes.setdefault(label, dict(kind=kind, scope=self.scope, name=name))

    def edge(self, a, relation, b, detail, status="Observed", site=None):
        if site:
            path, locator = site
        else:
            frame = sys._getframe(1)
            path = Path(frame.f_code.co_filename).relative_to(HERE.parent).as_posix()
            locator = f"L{frame.f_lineno}:1"
        origin = dict(source=self.scope.split("/")[0], file=path, locator=locator, detail=detail, status=status)
        self.edges.append({"from": self.node(a), "relation": relation, "to": self.node(b), "origin": origin})

    def ask(self, key, start, pattern):
        check(key not in self.queries, key)
        self.queries[key] = dict(start=self.node(start), pattern=pattern.split(), maxDepth=24)

    def ends(self, key):
        return {m["end"]["name"] for m in self.answers[key]}

    def review(self, key):
        return any(m["review"] for m in self.answers[key])


def analyze(trials, folder):
    check(len({t.scope for t in trials}) == len(trials), "duplicate case")
    doc = dict(dataset="billing-phase5", revision="fixture-v1", complete=True,
               nodes=[n for t in trials for n in t.nodes.values()], edges=[e for t in trials for e in t.edges])
    snapshot = cli(GRAPH, "pack", save(folder / "facts.json", doc))
    saved = save(folder / "snapshot.json", snapshot)
    graph = cli(GRAPH, "unpack", saved)
    check(graph == snapshot["graph"], "snapshot changed after reload")
    check(cli(GRAPH, "pack", save(folder / "reloaded.json", graph)) == snapshot,
          "normalization changed on reload")
    keys = [(t, k) for t in trials for k in t.queries]
    queries = save(folder / "queries.json", [t.queries[k] for t, k in keys])
    answer = cli(GRAPH, "query", saved, queries)
    check(answer["complete"] and answer["sha256"] == snapshot["sha256"], "wrong graph")
    for (trial, key), row in zip(keys, answer["results"], strict=True):
        check(not row["truncated"] and row["query"] == trial.queries[key], "incomplete query")
        trial.answers[key] = row["matches"]
    save(folder / "witnesses.json", answer)
    return dict(nodes=len(graph["nodes"]), edges=len(graph["edges"]), queries=len(keys), cases=len(trials))
