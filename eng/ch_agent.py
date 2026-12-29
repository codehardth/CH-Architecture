"""Opt-in local agent loop and CI hook. Use a trusted copy and installed ch-arch pair."""
import argparse
from pathlib import Path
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


def loop(args):
    scan = command(args)
    paths = [Path(args.policy or "architecture.yaml"), Path(args.baseline or "architecture.baseline.json")]
    originals = [p.read_bytes() for p in paths] if args.repair else []
    for attempt in range(4):
        report = subprocess.run(scan, stdout=subprocess.PIPE, timeout=600)
        sys.stdout.buffer.write(report.stdout)
        sys.stdout.buffer.flush()
        lines = report.stdout.splitlines()
        code = report.returncode
        if (code not in (0, 1, 2, 3) or not lines or not lines[0].startswith(b"CH-ARCH: ")
                or f" exit={code} ".encode() not in lines[0] or not lines[-1].startswith(b"NEXT_ACTION: ")):
            return 2
        if code == 0 and lines[-1] != b"NEXT_ACTION: DONE":
            return 2
        if code != 1 or lines[-1] != b"NEXT_ACTION: FIX_CODE" or not args.repair:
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
