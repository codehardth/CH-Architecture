"""Phase 3 synthetic checks. No private solution or network services needed."""
from collections import Counter
from copy import deepcopy
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

HERE = Path(__file__).resolve().parent
for name in ("poc-14n", "poc-14o", "poc-14p"):
    sys.path.insert(0, str(HERE.parent / name))
from delivery import baseline, gaps, replay as deliver
from report import summarize
from solution import capture
from transaction import compare_mq, replay as persist


def check(condition, why):
    if not condition:
        raise AssertionError(why)


def run(*args, exit_code=0):
    result = subprocess.run(["dotnet", *args], cwd=HERE, capture_output=True, text=True, timeout=180)
    check(result.returncode == exit_code, (result.returncode, result.stderr[:400]))
    return json.loads(result.stdout)


def binding_controls(probe, manifest, folder):
    cases = {
        "ClockName": ("pass", None), "Stamped": ("block", "id"), "ReadField": ("review", "mutable-field"),
        "Changed": ("block", "id"), "Cleared": ("pass", "callback"), "Conditional": ("review", "opaque"),
        "Nested": ("block", "id"), "ByReference": ("block", "opaque"),
    }
    entries = folder / "controls.json"
    entries.write_text(json.dumps([dict(method="Application/M:Shop.Controls." + name, scope="decision")
                                   for name in cases]))
    result = run(probe, manifest, entries)
    actual = {r["entry"].split(".")[-1]: r for r in result["results"]}
    check(actual.keys() == cases.keys(), "missing binding control")
    for name, (verdict, effect) in cases.items():
        row = actual[name]
        effects = [e["effect"] for e in row["evidence"]]
        check(row["verdict"] == verdict and (effect in effects if effect else not effects), (name, row))
    check(not any(e["target"] == "clock" and e["site"]["file"] == "Application/Controls.cs"
                  for p in result["coverage"] for e in p["effects"]), "nameof counted as a clock read")
    check(any(p["source"].endswith(".Controls.Stamped") and p["target"] == "id" for p in result["paths"]),
          "missing cross-project CreateVersion7(timestamp) path")
    print("14K/L eight binding and operation controls passed")


def calls(folder):
    solution = HERE / "fixtures/Study.sln"
    empty_map = folder.parent / "layers.json"
    empty_map.write_text("{}")
    try:
        capture(solution, folder.parent / "invalid-map", empty_map)
    except ValueError as error:
        check("layer map" in str(error), str(error))
    else:
        raise AssertionError("empty layer map exposed project names")
    capture(solution, folder)
    manifest = folder / "manifest.json"
    probe = HERE / "bin/Release/net10.0/Probe.dll"
    report = run(probe, manifest, HERE / "entries.json")
    binding_controls(probe, manifest, folder)
    cases = {
        "Pure": ("pass", "source-call"), "Shell": ("pass", "io"),
        "HiddenClock": ("block", "clock"), "HiddenWrite": ("block", "write"),
        "HiddenIo": ("block", "io"), "Fixed": ("pass", "callback"),
        "Generated": ("block", "id"), "Wrapped": ("block", "id"),
        "Captured": ("block", "captured-write"), "ReadCaptured": ("review", "mutable-capture"),
        "Unknown": ("review", "opaque"),
    }
    seen = {}
    for result in report["results"]:
        key = result["entry"].split("(")[0].split(".")[-1]
        verdict, effect = cases[key]
        check(result["verdict"] == verdict and key not in seen, key)
        paths = [e["path"] for e in result["evidence"] if e["effect"] == effect]
        check(paths, (key, effect))
        path = max(paths, key=len)
        check(path[0]["member"] == result["entry"], key)
        for step in path:
            lines = (HERE / "fixtures" / step["file"]).read_text().splitlines()
            check(0 < step["line"] <= len(lines) and 0 < step["column"] <= len(lines[step["line"] - 1]), step)
        if key not in ("Shell", "HiddenIo"):
            check([p["file"] for p in path[1:4]] ==
                  ["Application/Handler.cs", "Adapter/Service.cs", "Domain/Rules.cs"], key)
        if key in ("Fixed", "Generated", "Wrapped", "Captured", "ReadCaptured"):
            check(path[4]["member"] == "delegate.Invoke", key)
        seen[key] = verdict
    check(seen.keys() == cases.keys(), "missing entry")
    data = json.loads(manifest.read_bytes())
    incomplete = folder / "missing-status.json"
    incomplete.write_text(json.dumps({k: v for k, v in data.items() if k != "solutionRestore"}))
    invalid = subprocess.run(["dotnet", probe, incomplete], cwd=HERE, capture_output=True, timeout=60)
    check(invalid.returncode == 2 and not invalid.stdout, "missing restore status defaulted to success")
    check(all("NET10_0" in project["defines"].split(";") for project in data["projects"]),
          "missing framework compilation constants")
    totals = summarize(manifest, report)["layers"]
    check(report["complete"] and set(totals) == {"Application", "Adapter", "Domain"}, "incomplete solution")
    check(all(t["rebound"] == 1 and not t["unboundInvocations"] for t in totals.values()), "binding")
    check(all(totals[k]["references"] == totals[k]["directTypeUse"] == totals[k]["directCalled"] == 1
              for k in ("Application", "Adapter")), "observed edge")
    check(any(p["source"].endswith(".HiddenClock") and p["target"] == "clock" and len(p["steps"]) == 3
              for p in report["paths"]), "cross-project witness")
    broken = deepcopy(data)
    broken["solutionRestore"] = 1
    broken["projects"][0].update(restore="failed", build=False, codes=["NU1101"])
    bad = folder / "failed.json"
    bad.write_text(json.dumps(broken))
    partial = run(probe, bad, exit_code=2)
    check(not partial["complete"] and summarize(bad, partial)["layers"]["Domain"]["restoreFailures"] == 1,
          "failed restore hidden")

    def reject(path, result, reason):
        try:
            summarize(path, result)
        except ValueError:
            return
        raise AssertionError("invalid coverage accepted: " + reason)

    for invalid in ("missing", "false-complete", "wrong-layer", "source-drift"):
        altered = deepcopy(partial)
        if invalid == "missing":
            altered["coverage"].pop()
        elif invalid == "false-complete":
            altered["complete"] = True
        elif invalid == "wrong-layer":
            altered["coverage"][0]["layer"] = "Unrelated"
        else:
            altered["coverage"][0]["sourceHashes"][0] = "0" * 64
        reject(bad, altered, invalid)
    changed = deepcopy(data)
    changed["projects"][0]["defines"] += ";OTHER_BUILD"
    changed_file = folder / "changed.json"
    changed_file.write_text(json.dumps(changed))
    reject(changed_file, report, "stale build with identical file count")
    outside = deepcopy(data)
    outside["projects"][0]["references"].append("NotInSolution")
    outside_file = folder / "external.json"
    outside_file.write_text(json.dumps(outside))
    external = run(probe, outside_file, exit_code=2)
    domain = summarize(outside_file, external)["layers"]["Domain"]
    check(not external["complete"] and domain["missingReferences"] == 1 and domain["noObservedUse"] == 0,
          "missing project counted as covered")
    witness = {r["entry"].split("(")[0].split(".")[-1]: r["evidence"][-1]["path"] for r in report["results"]
               if r["entry"].endswith((".Pure", ".HiddenClock", ".Wrapped"))}
    print("14K/L", dict(Counter(seen.values())), "14O inventory, source drift and partial coverage controls passed")
    return dict(decisions=seen, witnesses=witness)


def handlers():
    results = run(HERE.parent / "poc-14m/bin/Release/net10.0/Leakage.dll")
    expected = {"forward": (0, 0), "alias": (0, 0), "recompute": (0, 10), "one-branch": (0, 1),
                "wrong-threshold": (1, 10)}
    check(len(results) == 5 and {r["name"] for r in results} == expected.keys(), "handler inventory")
    for row in results:
        a, b = expected[row["name"]]
        check(row["inputs"] == 10 and len(row["ordinary"]) == a and len(row["ignored"]) == b, row)
        check(row["verdict"] == ("block" if a or b else "pass"), row)
        if b == 1:
            check(row["ignored"] == [100000], "boundary clue")
    print("14M five handlers × ten input pairs passed")
    return results


def messaging():
    for engine in ("Wolverine", "MassTransit"):
        for scenario, count in [("baseline", 1), ("fanout", 2)]:
            source = baseline(engine, scenario)
            trace = deliver(source)
            check(not gaps(source, trace) and len(trace["deliveries"]) == count * 2 and
                  len(trace["effects"]) == count, (engine, scenario))
    source = baseline("Wolverine", "fanout")
    expected = {"outbox": ["event-chain"], "missing": ["receipt", "retry", "effect"],
                "handler": ["receipt", "retry", "effect"], "exchange": ["route"], "contract": ["receipt"],
                "retry-id": ["retry", "effect"], "attempt": ["retry"], "duplicate": ["effect"]}
    for fault, reasons in expected.items():
        check(gaps(source, deliver(source, fault)) == reasons, fault)
    drift = deepcopy(source)
    drift["destinations"][0]["durable"] = False
    check(gaps(drift, deliver(drift)) == ["destination"], "queue durability drift")
    source["destinations"].pop()
    check(gaps(source, deliver(source)) == ["destination"], "route drift")
    rows = persist()
    compare_mq(rows)
    drifted = deepcopy(rows)
    drifted[5]["stopped"]["lines"] = [[2, 20]]
    try:
        compare_mq(drifted)
    except AssertionError as error:
        check("partial commit" in str(error), str(error))
    else:
        raise AssertionError("MQ03 accepted a different partial commit with the same verdict")
    check([r["verdict"] for r in rows] == ["pass"] * 4 + ["block"] * 2 and
          all(r["stable"] for r in rows), "retry erased fault")
    check(rows[4]["stopped"]["lines"] == [[2, 20]] and rows[5]["stopped"]["outbox"] == [], "snapshot")
    print("14N four routes and ten fault controls, 14P six transaction controls passed")
    return dict(route=deliver(baseline("Wolverine", "fanout")), transactions=rows)


if __name__ == "__main__":
    evidence = dict(handlers=handlers(), messaging=messaging())
    with TemporaryDirectory() as tmp:
        evidence["paths"] = calls(Path(tmp) / "run")
    snapshot = HERE / "results/evidence.json"
    rendered = json.dumps(evidence, indent=2, sort_keys=True) + "\n"
    if sys.argv[1:] == ["--write"]:
        snapshot.write_text(rendered)
    else:
        check(snapshot.read_text() == rendered, "synthetic evidence drift")
