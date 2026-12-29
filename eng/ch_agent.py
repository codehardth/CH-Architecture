"""Opt-in local agent loop and CI hook. Use a trusted copy and installed ch-arch pair."""
import argparse
import json
from pathlib import Path
import re
import subprocess
import sys


def command(args):
    policy = args.policy or ("solution.yaml" if args.mode == "fast" else "architecture.yaml")
    if args.mode == "ci":
        scan = ["gate", "--base", args.base, "--head", args.head, "--guardrails"]
        for path in args.protect:
            scan += ["--protect", path]
    elif args.mode == "deep" or args.baseline:
        scan = ["baseline", "diff", "--baseline", args.baseline or "architecture.baseline.json"]
    else:
        scan = ["check"]
    return [args.tool, *scan, "--policy", policy, "--format", "llm", "--include-warnings"]


def validated_action(report, scope):
    """Check the CLI contract before forwarding a verdict or authorizing a repair."""
    lines = iter(report.stdout.splitlines())
    code = report.returncode

    def fields(pattern):
        match = re.fullmatch(pattern, next(lines, b""))
        if not match:
            raise ValueError("missing or malformed report field")
        return match.groups()

    status, exit_code, actual = fields(rb"CH-ARCH: ([A-Z_]+) exit=([0-3]) scope=([a-z-]+)")
    if code == 2 and scope == b"baseline-diff":
        scope = b"baseline"  # A failed scan has no comparison yet.
    if int(exit_code) != code or actual != scope:
        raise ValueError("wrong exit or scope")
    errors, warnings, unresolved, controls = map(int, fields(
        rb"ERRORS: (\d+) WARNINGS: (\d+) UNRESOLVED: (\d+) PROTECTED_CHANGES: (\d+)"))
    total = errors + warnings
    if controls > warnings or unresolved + controls > total or (controls and scope != b"gate"):
        raise ValueError("inconsistent summary")
    if scope != b"check" and code != 2:
        _, added, _, moved = map(int, fields(rb"EXISTING: (\d+) ADDED: (\d+) RESOLVED: (\d+) MOVED: (\d+)"))
        if added + controls != total or (scope == b"baseline-diff" and moved):
            raise ValueError("inconsistent comparison")

    shown, entries, truncated = fields(rb"SHOWN: (\d+)/(\d+) TRUNCATED: (true|false)")
    shown, entries = int(shown), int(entries)
    # The hook always includes warnings and uses the CLI's default limit.
    if shown != min(entries, 15) or entries > total:
        raise ValueError("inconsistent display counts")
    # Only a full check can group occurrences into a single displayed diagnostic.
    grouped = scope == b"check" and entries > 0
    if truncated == b"false" and (shown != entries or entries != total):
        raise ValueError("missing truncation flag")
    if not grouped and (entries != total or (truncated == b"true") != (shown < entries)):
        raise ValueError("unexpected grouped report")
    remaining = [errors, warnings, unresolved, controls]
    for _ in range(shown):
        severity, rule, path, count = fields(rb'\[(ERROR|WARNING)\] ([A-Z0-9]+) (".*") @ \d+:\d+ count=([1-9]\d*)')
        for value in (path, *fields(rb'  Code: (".*")'), *fields(rb'  Fix: (".*")')):
            if not isinstance(json.loads(value), str):
                raise ValueError("invalid diagnostic")
        count = int(count)
        remaining[0 if severity == b"ERROR" else 1] -= count
        if rule == b"FC012U":
            remaining[2] -= count
        if rule in (b"GATE003", b"GATE004", b"GATE005"):
            remaining[3] -= count
    if min(remaining) < 0 or (shown == entries and any(remaining)) or sum(remaining[:2]) < entries - shown:
        raise ValueError("diagnostics disagree with summary")
    fields(rb"DO_NOT: .+")
    action, = fields(rb"NEXT_ACTION: ([A-Z_]+)")
    if code == 2:
        expected = (b"CHECK_FAILED", 2, b"STOP_CHECK_FAILED")
    elif not total:
        expected = (b"PASS", 0, b"DONE")
    elif scope != b"baseline-diff" and code == 3 and not errors:
        expected = (b"REVIEW", 3, b"REQUEST_HUMAN_REVIEW")
    else:
        expected = (b"ADDITIONS" if scope == b"baseline-diff" else b"BLOCK", 1,
                    b"REQUEST_HUMAN_REVIEW" if warnings or unresolved or controls else b"FIX_CODE")
    if (status, code, action) != expected or next(lines, None) is not None:
        raise ValueError("inconsistent verdict")
    return action


def loop(args):
    scan = command(args)
    scope = {"gate": b"gate", "baseline": b"baseline-diff", "check": b"check"}[scan[1]]
    paths = [Path(args.policy or "architecture.yaml"), Path(args.baseline or "architecture.baseline.json")]
    originals = [p.read_bytes() for p in paths] if args.repair else []
    for attempt in range(4):
        report = subprocess.run(scan, stdout=subprocess.PIPE, timeout=600)
        try:
            action = validated_action(report, scope)
        except ValueError:
            print("STOP: malformed or inconsistent ch-arch report.", file=sys.stderr)
            return 2
        sys.stdout.buffer.write(report.stdout)
        sys.stdout.buffer.flush()
        code = report.returncode
        if action != b"FIX_CODE" or not args.repair:
            return code
        if attempt == 3:
            print("STOP: three repairs attempted. Request human review.", file=sys.stderr)
            return 1
        # The operator chooses a local executable. No model output is interpreted as a shell command.
        subprocess.run(args.repair, input=report.stdout, check=True, timeout=600)
        if any(p.read_bytes() != original for p, original in zip(paths, originals)):
            print("STOP: policy or baseline changed during repair.", file=sys.stderr)
            return 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("fast", "deep", "ci"))
    parser.add_argument("--tool", default="ch-arch")
    parser.add_argument("--policy")
    parser.add_argument("--baseline")
    parser.add_argument("--base")
    parser.add_argument("--head")
    parser.add_argument("--protect", action="append", default=[])
    parser.add_argument("--repair", nargs=argparse.REMAINDER, help="deep only, last option. Command reads report on stdin")
    args = parser.parse_args()
    if args.mode == "ci":
        if not args.base or not args.head or args.baseline:
            parser.error("ci requires --base and --head and does not accept --baseline")
    elif args.base or args.head or args.protect:
        parser.error("--base, --head and --protect require ci")
    if args.repair is not None and (args.mode != "deep" or not args.repair):
        parser.error("--repair requires deep and a command")
    try:
        return loop(args)
    except (OSError, subprocess.SubprocessError) as error:
        print(f"STOP: hook failed ({type(error).__name__}).", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
