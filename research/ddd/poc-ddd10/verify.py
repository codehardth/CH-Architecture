"""Independent expected outcomes for the Phase 5 experiments."""
import argparse
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

from study import BILLING, HERE, analyze, check, cli, save

for number in (11, 12, 14, 15):
    sys.path.insert(0, str(HERE.parent / f"poc-ddd{number}"))
import behavior
import events
import probe
import repository
import services
import transactions

EXPECTED = {
    "DDD10": {"root": "root-save", "projection": "projection", "direct": "child-commit",
              "insert": "projection-write", "delete": "projection-write",
              "generic": "child-commit", "rolled": "child-attempt", "unconfirmed": "review-owner"},
    "DDD11": {"Calculate": "calculation", "Persist": "persistence", "Coordinate": "orchestration",
              "Fixed": "calculation", "Hidden": "review-hidden-io", "Mixed": "review-mixed",
              "Unknown": "review-unresolved", "Recursive": "review-unresolved"},
    "DDD12": {"normal": "delivered", "rejected": "rejected", "rollback": "rollback", "early": "premature-publication",
              "lost": "lost", "uncleared": "not-cleared", "owner": "ownership", "leak": "internal-leak",
              "redelivery": "delivered", "duplicate": "duplicate-effect",
              "wrong-id": "save-conflict", "wrong-revision": "save-conflict",
              "missing-row": "save-conflict", "stale": "save-conflict"},
    "DDD14": {"forward": "forward", "alias": "forward", "duplicate": "review-duplicate",
              "override": "review-override", "drift": "review-duplicate",
              "catalog": "exempt", "report": "exempt", "settle": "exempt"},
    "DDD15": {"single": "single", "joint": "unapproved-joint", "atomic": "atomic", "split": "partial-commit",
              "same-connection": "partial-commit", "same-label": "partial-commit",
              "rollback": "atomic", "workflow": "recovered", "guarded": "stale-rejected", "unguarded": "lost-update"}
}


def observations(folder, fixture, traces):
    repos = [repository.replay(folder, fixture, name, route, confirmed) for name, route, confirmed in [
        ("root", "root", True), ("projection", "projection", True), ("direct", "child", True),
        ("generic", "generic", True), ("rolled", "rollback", True), ("unconfirmed", "child", False)]]
    repos.extend(repository.replay(folder, fixture, op, "projection", True, fault=op)
                 for op in ("insert", "delete"))
    issued = fixture["issued"]
    check(issued["raised"] == dict(commandKey="issue-41", invoiceId=41, revision=2, amount=50), "issue event")
    check(fixture["rejected"] == dict(save=None, raised=None), "event on rejection")
    row, event = issued["save"], issued["raised"]
    inputs = {
        "rejected": fixture["rejected"],
        "wrong-id": dict(save=row | {"id": 42}, raised=event),
        "wrong-revision": dict(save=row, raised=event | {"revision": 3}),
        "missing-row": dict(save=row | {"id": 42}, raised=event | {"invoiceId": 42}),
        "stale": dict(save=row | {"revision": 3}, raised=event | {"revision": 3}),
    }
    deliveries = [events.replay(folder, key, inputs.get(key, issued), key)
                  for key in EXPECTED["DDD12"]]
    events.ownership(deliveries)
    commits = [transactions.replay(folder, fixture, name, policy, fault) for name, policy, fault in [
        ("single", "single", None), ("joint", "workflow", "joint"), ("atomic", "atomic", None),
        ("split", "atomic", "split"), ("same-connection", "atomic", "two-commits"),
        ("same-label", "atomic", "reconnect"),
        ("rollback", "atomic", "rollback"), ("workflow", "workflow", None)]]
    commits.extend(transactions.stale_writer(folder, guard) for guard in (True, False))
    return {"DDD10": (repos, repository.assess), "DDD11": ([services.graph(r) for r in traces], services.assess),
            "DDD12": (deliveries, events.assess),
            "DDD14": ([behavior.graph(r) for r in fixture["handlers"]], behavior.assess),
            "DDD15": (commits, transactions.assess)}


def verify(folder, traces):
    experiments = observations(folder, cli(BILLING), traces)
    all_trials = [t for trials, _ in experiments.values() for t in trials]
    graph = analyze(all_trials, folder)
    cases = {}
    for poc, (trials, classify) in experiments.items():
        rows = {}
        for t in trials:
            name = t.scope.split("/")[1]
            verdict = classify(t)
            rows[name] = dict(verdict=verdict, **t.state)
        check({name: row["verdict"] for name, row in rows.items()} == EXPECTED[poc], (poc, rows))
        cases[poc] = rows
    for trial in experiments["DDD10"][0]:
        name = trial.scope.split("/")[1]
        check(trial.before == ([(41, 1)], [(1, 41, 50), (2, 42, 80)]), name)
        invoices = [(41, 2 if name == "root" else 1)]
        amount = 60 if name in ("root", "direct", "generic", "unconfirmed") else 50
        lines = [(1, 41, amount), (2, 42, 80)]
        if name == "insert":
            invoices.append((99, 1))
            check(trial.ends("writes") == {"invoices"}, "missed INSERT")
        elif name == "delete":
            lines.pop()
            check(trial.ends("writes") == {"lines"}, "missed DELETE")
        check(trial.after == (invoices, lines), (name, trial.after))
    recursive = next(t for t in experiments["DDD11"][0] if t.scope == "DDD11/Recursive")
    check(recursive.state["probe"] == "review" and recursive.ends("local") == {"recursive"}
          and recursive.review("local"), "recursive uncertainty lost")
    check(cases["DDD11"]["Hidden"]["probe"] == "block" and cases["DDD11"]["Fixed"]["probe"] == "pass",
          "lost callback sensitivity")
    messages = cases["DDD12"]
    for key in ("wrong-id", "wrong-revision", "missing-row", "stale"):
        check(messages[key]["history"] == ["raise", "collect", "save-conflict"], key)
    check(messages["normal"]["invoice"] == [2, "issued"] and messages["normal"]["payments"] ==
          [["issue-41/v1", 41, 50]] and messages["normal"]["outbox"] == ["issue-41/v1"], "commit state")
    check(messages["duplicate"]["payments"] == 2 * messages["normal"]["payments"], "duplicate control")
    check(messages["owner"]["mq06"] == ["WrongPublisher"] and
          "UnknownEvent" in messages["leak"]["mq06"], "MQ06 ownership")
    check(messages["redelivery"]["history"].count("publish") == 2 and
          messages["redelivery"]["payments"] == [["issue-41/v1", 41, 50]], "inbox deduplication")
    check(messages["rejected"]["invoice"] == [2, "issued"] and messages["early"]["invoice"] == [1, "draft"],
          "incorrect persisted event state")
    check(cases["DDD14"]["drift"]["drift"] == [100000] and cases["DDD14"]["override"]["ignored"] == [100000],
          "boundary behavior")
    tx = cases["DDD15"]
    check(tx["split"]["final"] == tx["rollback"]["final"] == tx["atomic"]["final"] == [2, 60, 60, 0],
          "split failure must be visible before recovery")
    check(tx["split"]["stopped"] == [2, 60, 0, 0] and tx["rollback"]["stopped"] == [1, 50, 0, 0],
          "lost intermediate state")
    for key in ("same-connection", "same-label"):
        check(tx[key]["stopped"] == tx[key]["final"] == tx["atomic"]["final"] and
              tx[key]["commits"] == [["Invoice"], ["Customer"]], "connection mistaken for transaction")
    check(tx["guarded"]["final"] == [2, 60, 0, 0] and tx["unguarded"]["final"] == [3, 70, 0, 0], "stale writer")
    return dict(graph=graph, cases=cases)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--export", type=Path, help="new directory for synthetic graph and witnesses")
    args = parser.parse_args()
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        result = verify(folder, probe.capture(folder))
        if args.export:
            args.export.mkdir(parents=True, exist_ok=False)
            for file in ("facts.json", "snapshot.json", "queries.json", "witnesses.json"):
                (args.export / file).write_bytes((folder / file).read_bytes())
    output = HERE / "results/evidence.json"
    if args.write:
        save(output, result)
    check(json.loads(output.read_bytes()) == result, "evidence drift")
    print("Phase 5 passed", result["graph"])
