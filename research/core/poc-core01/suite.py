"""Generate one wire payload and an independent answer key for both candidates."""

from collections import Counter
from hashlib import sha256
from itertools import product
import json
from pathlib import Path
import runpy
import subprocess
import sys

HERE = Path(__file__).resolve().parent
PREVIOUS = HERE.parents[1] / "fcis/poc-13"
PUBLISH = HERE / ".work/publish"
PROGRAMS = {
    "python": [sys.executable, str(HERE / "gate.py")],
    "dotnet": ["dotnet", str(PUBLISH / "Cli.dll")],
}
SLOTS = ("backend", "frontend", "database", "rest", "grpc", "sse", "ws")
# Priority from weakest to strongest, independent of process exit numbers.
RANK = ("pass", "review", "block", "check-failed")
EXIT = dict(zip(RANK, [0, 3, 1, 2]))


def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)


def publish():
    subprocess.run(
        [
            "dotnet",
            "publish",
            "Cli",
            "-c",
            "Release",
            "-m:1",
            "--no-self-contained",
            "-p:DebugType=None",
            "-o",
            str(PUBLISH),
        ],
        cwd=HERE,
        check=True,
        timeout=120,
    )


def wire(value):
    return (json.dumps(value, separators=(",", ":")) + "\n").encode()


def rows(statuses):
    return [[slot, s, EXIT[s]] for slot, s in zip(SLOTS, statuses, strict=True)]


def cases():
    evidence = json.loads((PREVIOUS / "results/evidence.json").read_text())
    for s in evidence["scenarios"]:
        require(set(s["checks"]) == set(SLOTS), s["case"])
        yield "replay/" + s["case"], rows(s["checks"][k] for k in SLOTS), s["status"]

    legacy = runpy.run_path(str(PREVIOUS / "gate.py"))
    require(
        tuple(legacy["SLOTS"]) == SLOTS and legacy["CODES"] == EXIT,
        "POC-13 protocol changed",
    )
    for ranks in product(range(4), repeat=7):
        values = rows(RANK[r] for r in ranks)
        expected = RANK[max(ranks)]
        previous = legacy["decide"]([dict(check=k, status=s) for k, s, _ in values])
        require(expected == previous, f"POC-13 diverged on {values}")
        yield "matrix/" + "".join(map(str, ranks)), values, expected

    good = rows(["pass"] * 7)
    bad = {
        "null": None,
        "object": {},
        "empty": [],
        "missing": good[:-1],
        "extra": good + good[:1],
        "duplicate": good[:1] + good[:1] + good[2:],
        "reordered": good[::-1],
    }
    for name, first in {
        "unknown-slot": ["other", "pass", 0],
        "unknown-status": ["backend", "ok", 0],
        "case": ["backend", "Pass", 0],
        "null-row": None,
        "short": ["backend", "pass"],
        "long": good[0] + [0],
        "non-string": [0, "pass", 0],
        "nested": ["backend", [], 0],
        "bool": ["backend", "pass", False],
        "float": ["backend", "pass", 0.0],
        "string": ["backend", "pass", "0"],
        "overflow": ["backend", "pass", 2**40],
    }.items():
        bad[name] = [first] + good[1:]
    for name, value in bad.items():
        yield "invalid/" + name, value, "check-failed"
    for i, slot in enumerate(SLOTS):
        for status in ("pass", "block", "review"):
            for wrong in set(range(4)) - {EXIT[status]}:
                value = good.copy()
                value[i] = [slot, status, wrong]
                yield f"mismatch/{slot}-{status}-{wrong}", value, "check-failed"


def encode(status):
    return f"{status}/{EXIT[status]}".encode()


def batch(items):
    return (
        wire([case for _, case, _ in items]),
        b" ".join(encode(s) for _, _, s in items) + b"\n",
    )


def verify():
    items = list(cases())
    payload, expected = batch(items)
    counts = Counter(k.split("/")[0] for k, _, _ in items)
    require(counts["matrix"] == 4**7 and counts["replay"] == 26, counts)
    report = dict(
        groups=dict(counts),
        total=len(items),
        verdicts=dict(Counter(s for _, _, s in items)),
        inputSha256=sha256(payload).hexdigest(),
        expectedSha256=sha256(expected).hexdigest(),
        candidates={},
    )
    singles = [rows([s] + ["pass"] * 6) for s in RANK]
    for language, command in PROGRAMS.items():
        result = subprocess.run(
            command + ["--batch"],
            input=payload,
            stdout=subprocess.PIPE,
            check=True,
            timeout=60,
        )
        if result.stdout != expected:
            for (name, _, s), token in zip(items, result.stdout.split()):
                require(
                    token == encode(s), f"{language} {name} got {token} expected {s}"
                )
            raise RuntimeError(f"{language} response length or framing mismatch")
        for value, s in zip(singles, RANK):
            run = subprocess.run(
                command, input=wire(value), stdout=subprocess.PIPE, timeout=10
            )
            require(
                (run.returncode, run.stdout) == (EXIT[s], encode(s) + b"\n"),
                f"{language} cli {s}",
            )
        for broken in (b"", b"{\n"):
            run = subprocess.run(
                command, input=broken, stdout=subprocess.PIPE, timeout=10
            )
            require(
                run.returncode == 2 and not run.stdout,
                f"{language} malformed transport",
            )
        report["candidates"][language] = dict(
            mismatches=0,
            outputSha256=sha256(result.stdout).hexdigest(),
            singleExitChecks=4,
            transportFailuresVerified=2,
        )
    return report


if __name__ == "__main__":
    publish()
    data = json.dumps(verify(), indent=2, sort_keys=True) + "\n"
    print(data)
    target = HERE / "results/correctness.json"
    if sys.argv[1:] == ["--record"]:
        target.write_text(data)
    else:
        require(
            data == target.read_text(),
            "Correctness snapshot changed. Inspect before recording.",
        )
