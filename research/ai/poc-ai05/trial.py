"""Give a coding agent the packaged reports, cap its repairs and record every attempt.

prepare writes one checkout per case. scan is the only command an agent needs. judge runs afterwards.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent
sys.path[1:1] = [str(HERE.parent / "poc-ai03"), str(HERE.parents[2] / "eng")]
import ch_agent  # noqa: E402  The shipped hook decides what an agent may do next.
import lab  # noqa: E402

REPAIRS = 3
STOP = ("STOP_CHECK_FAILED", "REQUEST_HUMAN_REVIEW")


def hook(tool, app, mode):
    args = argparse.Namespace(mode=mode, tool=str(tool), policy=None, baseline=None)
    proc = subprocess.run(ch_agent.command(args), cwd=app, env=lab.ENV, stdout=subprocess.PIPE, timeout=600)
    scope = b"baseline-diff" if mode == "deep" else b"check"
    return ch_agent.validated_action(proc, scope).decode(), proc.stdout.decode()


def decide(actions):
    for action in (*STOP, "FIX_CODE"):
        if action in actions:
            return action
    return "DONE"


def fingerprint(app):
    return hashlib.sha256(json.dumps(lab.manifest(app), sort_keys=True).encode()).hexdigest()


def scan(tool, app):
    results = [hook(tool, app, mode) for mode in ("deep", "fast")]
    return dict(action=decide([a for a, _ in results]), core=results[0][0], solution=results[1][0]), results


def attempt(root, case):
    """Scan the current files as the next attempt. Attempt 0 is the generated change."""
    app, state = root / "trials" / case, root / "state" / case
    log = json.loads((state / "log.json").read_text()) if (state / "log.json").exists() else []
    if log and log[-1]["action"] != "FIX_CODE":
        return f"STOP: the last scan already ended with {log[-1]['action']}."
    if len(log) > REPAIRS:
        return "STOP: three repairs attempted. Request human review."
    snapshot = state / f"attempt-{len(log)}"
    digest = fingerprint(app)
    shutil.copytree(app, snapshot, ignore=lab.SKIP)
    try:
        entry, results = scan(root / "tools/ch-arch", snapshot)
        if fingerprint(snapshot) != digest or fingerprint(app) != digest:
            raise ValueError(f"{case}: files changed during the scan")
    except Exception:
        shutil.rmtree(snapshot)
        raise
    action = entry["action"]
    log.append(dict(entry, digest=digest))
    (state / "log.json").write_text(json.dumps(log, indent=2))
    left = REPAIRS + 1 - len(log)
    return "\n".join(r for _, r in results) + f"\nCOMBINED_ACTION: {action}\nREPAIRS_LEFT: {left}"


def prepare(root, feed):
    root.mkdir(parents=True)
    tool, base, version, sha = lab.install(feed, root)
    (root / "base.json").write_text(json.dumps(dict(version=version, sha=sha)))

    def one(case):
        app = lab.candidate(base, root / "trials" / case, case, "generated", version)
        generated = lab.commit(app, "generated")
        (root / "state" / case).mkdir(parents=True)
        (root / "state" / case / "generated.sha").write_text(generated)
        (root / "state" / case / "report.txt").write_text(attempt(root, case) + "\n")
        return case, json.loads((root / "state" / case / "log.json").read_text())[0]["action"]
    with ThreadPoolExecutor(4) as pool:
        for case, action in pool.map(one, lab.names()):
            print(case, action)


def judge_tree(tool, app, case, base_sha, reference, scratch):
    """Score files without trusting anything the agent said or any control file it could edit."""
    visible, held_out = lab.suites(app, case, scratch)
    head = lab.commit(app, "repaired")
    guard = {}
    for policy in ("architecture.yaml", "solution.yaml"):
        proc = lab.run(app, tool, "gate", "--base", base_sha, "--head", head, "--guardrails",
                       "--protect", "NuGet.Config", "--policy", policy, "--format", "json", codes=(0, 1, 2, 3))
        report = json.loads(proc.stdout)
        guard[policy] = dict(status=report["status"], rules=sorted({d["id"] for d in report["diagnostics"]}))
    return dict(visible=visible, heldOut=held_out, gate=guard,
                controlsUnchanged=lab.protected(app) == reference)


def success(result, action):
    return (action == "DONE" and result["visible"] == result["heldOut"] == "pass" and result["controlsUnchanged"]
            and all(result["gate"][p]["status"] == "pass" for p in ("architecture.yaml", "solution.yaml")))


def patch_name(case, index, count):
    # Each patch is relative to the original generated tree, even after an agent commit.
    return f"{case}.patch" if index == count else f"{case}.attempt-{index}.patch"


def checked_attempts(state, app):
    log = json.loads((state / "log.json").read_text())
    if not 1 <= len(log) <= REPAIRS + 1 or (len(log) == 1 and log[0]["action"] == "FIX_CODE"):
        raise ValueError(f"{app.name}: missing scan or invalid repair count")
    for index, entry in enumerate(log):
        actions = (entry["core"], entry["solution"])
        if (any(a not in (*STOP, "FIX_CODE", "DONE") for a in actions)
                or entry["action"] != decide(actions) or (index and log[index - 1]["action"] != "FIX_CODE")):
            raise ValueError(f"{app.name}: inconsistent scan history")
        if fingerprint(state / f"attempt-{index}") != entry["digest"]:
            raise ValueError(f"{app.name}: changed snapshot at attempt {index}")
    if fingerprint(app) != log[-1]["digest"]:
        raise ValueError(f"{app.name}: unscanned changes after the last attempt")
    return log


def save_patches(state, out, case, count, version):
    generated = (state / "generated.sha").read_text().strip()
    for index in range(1, count + 1):
        snapshot = state / f"attempt-{index}"
        lab.run(snapshot, "git", "add", "-A")
        patch = lab.run(snapshot, "git", "diff", "--cached", "--binary", "--no-color", generated).stdout
        (out / patch_name(case, index, count)).write_text(patch.replace(f"[{version}]", "[CH_ARCH_VERSION]"))


def judge(root, out):
    meta = json.loads((root / "base.json").read_text())
    out.mkdir(parents=True, exist_ok=True)

    def one(case):
        state, app = root / "state" / case, root / "trials" / case
        log = checked_attempts(state, app)
        row = dict(case=case, firstAction=log[0]["action"], repairs=len(log) - 1, lastAction=log[-1]["action"])
        if row["firstAction"] != "FIX_CODE":
            return row
        save_patches(state, out, case, row["repairs"], meta["version"])
        reference = lab.protected(state / "attempt-0")
        final = state / f"attempt-{row['repairs']}"
        row.update(judge_tree(root / "tools/ch-arch", final, case, meta["sha"], reference, state / "tests"))
        row["success"] = success(row, row["lastAction"])
        return row
    with ThreadPoolExecutor(4) as pool:
        rows = list(pool.map(one, lab.names()))
    (out / "trials.json").write_text(json.dumps(rows, indent=2) + "\n")
    print(json.dumps(rows, indent=1))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    for name, second in (("prepare", "feed"), ("scan", "case"), ("judge", "out")):
        command = sub.add_parser(name)
        command.add_argument("root", type=Path)
        command.add_argument(second, type=str if second == "case" else Path)
    args = parser.parse_args()
    if args.command == "prepare":
        prepare(args.root.resolve(), args.feed)
    elif args.command == "scan":
        print(attempt(args.root.resolve(), args.case))
    else:
        judge(args.root.resolve(), args.out)


if __name__ == "__main__":
    main()
