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


def calls(folder):
    capture(HERE / "fixtures/Study.sln", folder, {})
    manifest = folder / "manifest.json"
    probe = HERE / "bin/Release/net10.0/Probe.dll"
    report = run(probe, manifest, HERE / "entries.json")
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
    check(all("NET10_0" in project["defines"].split(";") for project in data["projects"]),
          "missing framework compilation constants")
    totals = summarize(data, report)["layers"]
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
    check(not partial["complete"] and summarize(broken, partial)["layers"]["Domain"]["restoreFailures"] == 1,
          "failed restore hidden")
    for invalid in ("missing", "false-complete", "wrong-layer"):
        altered = deepcopy(partial)
        if invalid == "missing":
            altered["coverage"].pop()
        elif invalid == "false-complete":
            altered["complete"] = True
        else:
            altered["coverage"][0]["layer"] = "Unrelated"
        try:
            summarize(broken, altered)
        except ValueError:
            continue
        raise AssertionError("invalid coverage accepted: " + invalid)
    witness = {r["entry"].split("(")[0].split(".")[-1]: r["evidence"][-1]["path"] for r in report["results"]
               if r["entry"].endswith((".Pure", ".HiddenClock", ".Wrapped"))}
    print("14K/L", dict(Counter(seen.values())), "14O three projects and incomplete restore control passed")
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
    source["destinations"].pop()
    check(gaps(source, deliver(source)) == ["destination"], "route drift")
    rows = persist()
    compare_mq(rows)
    check([r["verdict"] for r in rows] == ["pass"] * 4 + ["block"] * 2 and
          all(r["stable"] for r in rows), "retry erased fault")
    check(rows[4]["stopped"]["lines"] == [[2, 20]] and rows[5]["stopped"]["outbox"] == [], "snapshot")
    print("14N four routes and nine fault controls, 14P six transaction controls passed")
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
