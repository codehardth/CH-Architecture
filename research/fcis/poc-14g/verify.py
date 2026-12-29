"""Execute the five Billing experiments under two real process time zones."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
from zoneinfo import ZoneInfo

from store import Repository

HERE = Path(__file__).resolve().parent
DLL = "bin/Release/net10.0/Billing.dll"
BEFORE = "2026-03-31T16:59:59.999999Z"
AT = "2026-03-31T17:00:00Z"
AFTER = "2026-03-31T17:00:00.000001Z"
HOSTS = ("UTC", "Asia/Bangkok")
BILLING = ZoneInfo("Asia/Bangkok")


def expect(actual, expected, case):
    if actual != expected:
        raise AssertionError(f"{case}: {actual!r} != {expected!r}")


def command(key, action="create", amount=50, identity=41):
    return dict(key=key, action=action, id=identity, amount=amount)


def invoice(amount=50, period=202603, stage="draft", revision=1):
    return dict(id=41, period=period, amount=amount, stage=stage, revision=revision)


@contextmanager
def probe(host):
    with subprocess.Popen(["dotnet", DLL], cwd=HERE, env={**os.environ, "TZ": host},
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as proc:
        def decide(current, cmd, route="api", first=BEFORE, second=AT):
            payload = dict(route=route, command=cmd, current=current, first=first, second=second)
            print(json.dumps(payload), file=proc.stdin, flush=True)
            result = json.loads(proc.stdout.readline())
            expect(result["key"], cmd["key"], "command identity")
            return result

        try:
            hello = json.loads(proc.stdout.readline())
            expect(hello["host"], host, "wrong host")
            yield hello, decide
        finally:
            proc.stdin.close()
        expect(proc.wait(timeout=15), 0, "probe exit")


def interval(host, rows):
    # Keep the seventh fractional digit for the .NET tick boundaries.
    edges = ["2026-02-28T23:59:59.9999999", "2026-03-01T00:00:00.0000000",
             "2026-03-01T00:00:00.0000001", "2026-03-31T23:59:59.9999999",
             "2026-04-01T00:00:00.0000000", "2026-04-01T00:00:00.0000001"]
    expect([r["at"] for r in rows], [t + "+00:00" for t in edges], "interval inputs")
    expect([r["inside"] for r in rows], [False, True, True, True, False, False], "UTC interval")
    for row in rows:
        at = datetime.fromisoformat(row["at"])
        expect(row["utcDay"], str(at.date()), "UTC day")
        expect(row["billingDay"], str(at.astimezone(BILLING).date()), "business day")
    drift = [i for i, row in enumerate(rows) if row["inside"] != row["ambientInside"]]
    expect(drift, [0, 3] if host == "Asia/Bangkok" else [], "ambient time control")
    return dict(ambientMismatchIndices=drift, inside=[r["inside"] for r in rows])


def temporal(host, decide, folder):
    faults = {}
    for name, first in (("before", BEFORE), ("at", AT), ("after", AFTER)):
        at = datetime.fromisoformat(first.replace("Z", "+00:00"))
        day = at.astimezone(BILLING).date()
        for route in ("api", "import", "reread", "utc", "host"):
            observations = []

            def run_command(row, cmd):
                result = decide(row, cmd, route, first, AFTER)
                observations.append(result)
                return result

            for trial in range(2):
                repo = Repository(folder / f"{name}-{route}-{trial}.db")
                expect(repo.execute(run_command, command(name)), "accepted", "command")
                expect(repo.snapshot(), dict(invoices=[observations[-1]["save"]],
                                             events=[dict(key=name, invoice=41, revision=1)]), "commit")
            result, repeat = observations
            expect(repeat, result, "repeat command")
            if route in ("api", "import"):
                local = at.astimezone(BILLING).isoformat()
                expect(decide(None, command(name), route, local, AFTER), result, "same instant with offset")
            expect(result["auditDay"], str(at.astimezone(timezone.utc).date()), "audit")
            expect(result["booked"], str(day), "booking")
            expect(result["reason"], "accepted", "creation")
            wrong = (route == "reread" and name == "before") or (
                name != "before" and (route == "utc" or (route == "host" and host == "UTC")))
            expect(result["reads"], 2 if route == "reread" else 1, "clock reads")
            expected_day = ("2026-04-01" if name == "before" else "2026-03-31") if wrong else str(day)
            expect(result["effective"], expected_day, "decision calendar")
            period = int(expected_day[:7].replace("-", ""))
            expect(result["save"], invoice(period=period), "stored period")
            if wrong or result["reads"] != 1:
                faults[f"{route}/{name}"] = dict(reads=result["reads"], booked=result["booked"],
                                                effective=result["effective"], period=result["save"]["period"])
    return faults


def values_control():
    # The intentional failure below builds a different target. Refresh the DLL we actually probe.
    build = ["dotnet", "build", "-c", "Release", "--no-restore"]
    subprocess.run(build + ["-p:InvalidUse=false"], cwd=HERE, timeout=180, check=True)
    generated = list((HERE / "obj/Release/net10.0/generated/Vogen").rglob("*GeneratedId.g.cs"))
    expect(len(generated), 1, "generated typed ID")
    result = subprocess.run(build + ["-p:InvalidUse=true"],
                            cwd=HERE, capture_output=True, text=True, timeout=180,
                            env={**os.environ, "DOTNET_CLI_UI_LANGUAGE": "en"})
    # MSBuild repeats diagnostics in the summary. Preserve distinct source sites.
    errors = set(re.findall(r"^(.+?): error ([A-Z]+[0-9]+):", result.stdout + result.stderr, re.M))
    if result.returncode != 1 or len(errors) != 1:
        raise AssertionError(result.stdout + result.stderr)
    (location, code), = errors
    if code != "VOG009" or not re.search(r"(?:^|/)InvalidUse\.cs\(\d+,\d+\)$", location):
        raise AssertionError(result.stdout + result.stderr)
    return "VOG009"


def values(observed):
    contract = dict(accepted=[1, 41], equal=True, sameHash=True, distinct=True, keys=2)
    expect(observed, dict(handwritten=contract, generated=contract, useSite="rejected",
                          beforeKeys=1, copyStable=True, aliasChanged=True), "value semantics")
    return observed


def replay(folder, decide, route):
    repo = Repository(folder / f"{route}.db")
    expected = dict(invoices=[], events=[])
    trace = {}

    def step(key, action, reason, saved=None, *, amount=50, identity=41, at=BEFORE, fault=False):
        cmd = command(key, action, amount, identity)
        result = repo.execute(lambda row, c: decide(row, c, route, at), cmd, fault=fault)
        expect(result, reason, (route, key))
        calls = ["load"]
        if saved:
            calls.extend(["save", "enqueue"])
            expected["invoices"] = [saved]
            expected["events"].append(dict(key=key, invoice=saved["id"], revision=saved["revision"]))
        elif fault:
            calls.append("save")
        expect(repo.calls, calls, (route, key, "repository calls"))
        observed = repo.snapshot()
        expect(observed, expected, (route, key, "committed state"))
        trace[key + ("-fault" if fault else "")] = dict(
            result=result, calls=repo.calls, row=observed["invoices"], events=len(observed["events"]))

    step("absent", "edit", "missing")
    step("invalid-id", "create", "identity", identity=0)
    step("created", "create", "accepted", invoice())
    step("duplicate-create", "create", "transition")
    step("changed-id", "edit", "identity", identity=42)
    step("early-close", "close", "transition")
    step("invalid-edit", "edit", "amount", amount=0)
    step("edited", "edit", "interrupted", amount=60, fault=True)
    step("edited", "edit", "accepted", invoice(60, revision=2), amount=60)
    # A rejected next-period edit must leave the earlier draft available for the in-period control.
    step("rollover", "edit", "period", amount=70, at=AT)
    step("issued", "issue", "accepted", invoice(60, stage="issued", revision=3))
    step("closed", "close", "accepted", invoice(60, stage="closed", revision=4))
    step("closed-edit", "edit", "transition", amount=70, at=AFTER)
    return trace


def write_limits(folder, decide, route):
    # The same period range must apply to new and reloaded rows.
    repo = Repository(folder / f"{route}-period.db")
    empty = repo.snapshot()
    for year, reason in (("0999", "period"), ("1000", "accepted")):
        at = f"{year}-01-15T00:00:00Z"
        result = repo.execute(lambda row, c: decide(row, c, route, at), command(year))
        expect(result, reason, (route, year))
        if reason == "period":
            expect(repo.calls, ["load"], "invalid period calls")
            expect(repo.snapshot(), empty, "invalid period state")
    expect(repo.snapshot(), dict(invoices=[invoice(period=100001)],
                                 events=[dict(key="1000", invoice=41, revision=1)]), "first valid period")

    def apply(row, c):
        return decide(row, c, route)

    limit = 2**31 - 1
    for action in ("edit", "issue", "close"):
        repo = Repository(folder / f"{route}-limit-{action}.db")
        # Seed a draft, then reach the last representable revision via a real command.
        repo.execute(lambda row, c: dict(key=c["key"], reason="accepted", save=invoice(revision=limit - 1)),
                     command("seed"))
        advance = "issue" if action == "close" else "edit"
        expect(repo.execute(apply, command("last", advance)), "accepted", (route, action, "last revision"))
        before = repo.snapshot()
        expect(before, dict(invoices=[invoice(stage="issued" if advance == "issue" else "draft", revision=limit)],
                            events=[dict(key="seed", invoice=41, revision=limit - 1),
                                    dict(key="last", invoice=41, revision=limit)]), "last commit")
        expect(repo.execute(apply, command("overflow", action)), "revision", (route, action, "overflow"))
        expect(repo.calls, ["load"], "overflow calls")
        expect(repo.snapshot(), before, "overflow state")


def invariants(folder, decide):
    checks = {}
    for route in ("api", "import", "unsafe"):
        for amount in (-1, 0, 1, 50, 100_000, 100_001):
            case = f"{route}/{amount}"
            repo = Repository(folder / f"{route}-{amount}.db")
            before = repo.snapshot()
            reason = repo.execute(lambda row, c: decide(row, c, route), command("create", amount=amount))
            after = repo.snapshot()
            valid = amount in (1, 50, 100_000)
            accepted = valid or route == "unsafe"
            expect(reason, "accepted" if accepted else "amount", case)
            expect(repo.calls, ["load", "save", "enqueue"] if accepted else ["load"], case)
            committed = dict(invoices=[invoice(amount)], events=[dict(key="create", invoice=41, revision=1)])
            expect(after, committed if accepted else before, case)
            bypass = not valid and after != before
            checks[case] = "bypass" if bypass else reason
    for field, bad in (("stage", "other"), ("amount", 0), ("period", 202613), ("revision", 0), ("id", 0)):
        result = decide(invoice() | {field: bad}, command("reload", "edit"))
        expect((result["reason"], result["save"]), ("corrupt", None), field)
    return checks


def run():
    evidence = {"14G": {}, "14Q": {}, "DDD09-consumer": values_control()}
    for host in HOSTS:
        with probe(host) as (hello, decide), TemporaryDirectory() as temp:
            evidence["14G"][host] = interval(host, hello["interval"])
            evidence["14Q"][host] = temporal(host, decide, Path(temp))
            shared = {"DDD09": values(hello["values"]), "DDD13": invariants(Path(temp), decide)}
            for route in ("api", "import"):
                write_limits(Path(temp), decide, route)
                trace = replay(Path(temp), decide, route)
                expect(trace, shared.setdefault("DDD08", trace), "same lifecycle across routes")
            for key, result in shared.items():
                expect(result, evidence.setdefault(key, result), (key, "same across hosts"))
    return evidence


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true", help="refresh synthetic evidence after checks")
    args = parser.parse_args()
    path = HERE / "results/evidence.json"
    evidence = run()
    if args.write:
        path.write_text(json.dumps(evidence, indent=2) + "\n")
    expect(evidence, json.loads(path.read_text()), "snapshot")
    print("14G and 14Q passed on both hosts. DDD08, DDD09 and DDD13 passed including negative controls.")
