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
              "generic": "child-commit", "rolled": "child-attempt", "unconfirmed": "review-owner"},
    "DDD11": {"Calculate": "calculation", "Persist": "persistence", "Coordinate": "orchestration",
              "Fixed": "calculation", "Hidden": "review-hidden-io", "Mixed": "review-mixed",
              "Unknown": "review-unresolved"},
    "DDD12": {"normal": "delivered", "rejected": "rejected", "rollback": "rollback", "early": "premature-publication",
              "lost": "lost", "uncleared": "not-cleared", "owner": "ownership", "leak": "internal-leak",
              "redelivery": "delivered", "duplicate": "duplicate-effect"},
    "DDD14": {"forward": "forward", "alias": "forward", "duplicate": "review-duplicate",
              "override": "review-override", "drift": "review-duplicate",
              "catalog": "exempt", "report": "exempt", "settle": "exempt"},
    "DDD15": {"single": "single", "joint": "unapproved-joint", "atomic": "atomic", "split": "partial-commit",
              "same-connection": "partial-commit",
              "rollback": "atomic", "workflow": "recovered", "guarded": "stale-rejected", "unguarded": "lost-update"}
}


def observations(folder, fixture, traces):
    repos = [repository.replay(folder, fixture, name, route, confirmed) for name, route, confirmed in [
        ("root", "root", True), ("projection", "projection", True), ("direct", "child", True),
        ("generic", "generic", True), ("rolled", "rollback", True), ("unconfirmed", "child", False)]]
    issued = fixture["issued"]
    check(issued["raised"] == dict(commandKey="issue-41", invoiceId=41, revision=2, amount=50), "issue event")
    check(fixture["rejected"] == dict(save=None, raised=None), "event on rejection")
    deliveries = [events.replay(folder, key, fixture["rejected"] if key == "rejected" else issued, key)
                  for key in EXPECTED["DDD12"]]
    events.ownership(deliveries)
    commits = [transactions.replay(folder, fixture, name, policy, fault) for name, policy, fault in [
        ("single", "single", None), ("joint", "workflow", "joint"), ("atomic", "atomic", None),
        ("split", "atomic", "split"), ("same-connection", "atomic", "two-commits"),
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
    for name, row in cases["DDD10"].items():
        check(row["revision"] == (2 if name == "root" else 1), name)
        check(row["amounts"] == ([50, 80] if name in ("projection", "rolled") else [60, 80]), name)
    check(cases["DDD11"]["Hidden"]["probe"] == "block" and cases["DDD11"]["Fixed"]["probe"] == "pass",
          "lost callback sensitivity")
    messages = cases["DDD12"]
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
    check(tx["same-connection"]["final"] == tx["atomic"]["final"] and
          tx["same-connection"]["commits"] == [["Invoice"], ["Customer"]], "connection mistaken for transaction")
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
