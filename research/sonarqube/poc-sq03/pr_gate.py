"""Run a trusted CH policy on a PR checkout without requiring Sonar credentials."""

import argparse, json, os, signal, subprocess, sys, yaml
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
sys.path[:0] = [str(ROOT / "research/sonarqube/poc-sq02"), str(ROOT / "research/fcis/poc-05")]
from export import translate
from scan import parse

CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}


def failure(reason):
    return dict(status="check-failed", reason=reason)


def decide(rc, stdout, policy, source):
    try:
        data = json.loads(stdout)
        status = data["status"]
        if status == "check-failed":
            return failure("scan incomplete")
        if status not in CODES or rc != CODES[status]:
            return failure("exit mismatch")
        entries = data["entries"]
        if {k: v["entry"] for k, v in entries.items()} != policy["entries"]:
            return failure("entry mismatch")
        report = translate(data, source)
        return dict(status=status, entries=len(entries), findings=len(report["issues"]))
    except (KeyError, TypeError, ValueError, OSError, AttributeError):
        return failure("invalid evidence")


def invoke(cmd, timeout, policy, source):
    try:
        with subprocess.Popen(
            cmd,
            cwd=ROOT / "research/fcis/poc-05",
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            start_new_session=True,
        ) as proc:
            try:
                out, _ = proc.communicate(timeout=timeout)
            except subprocess.TimeoutExpired:
                try:
                    os.killpg(proc.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
                proc.communicate()
                return failure("timeout")
            return decide(proc.returncode, out, policy, source)
    except OSError:
        return failure("scanner unavailable")


def check(path, timeout):
    try:
        config, source, _ = parse(path)
    except (KeyError, TypeError, ValueError, OSError, AttributeError, yaml.YAMLError):
        return failure("invalid policy")
    return invoke(
        [sys.executable, "scan.py", "--policy", path, "--json"], timeout, config, source
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("policy", type=Path)
    parser.add_argument("--timeout", type=int, default=240)
    args = parser.parse_args()
    result = check(args.policy.resolve(), args.timeout)
    print(json.dumps(result, sort_keys=True))
    sys.exit(CODES[result["status"]])
