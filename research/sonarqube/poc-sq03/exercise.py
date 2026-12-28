"""Exercise the actual PR adapter on three capabilities and two failure paths."""

from pathlib import Path
import json, subprocess, sys, tempfile, yaml

HERE = Path(__file__).resolve().parent
P05 = HERE.parents[1] / "fcis/poc-05"


def exercise(work):
    policy = yaml.safe_load((P05 / "architecture.yaml").read_text())
    policy["root"] = str(P05 / "Demo")
    rows = []
    for label, entry, expected, rc in [
        ("pure", "fixed", "pass", 0),
        ("effect", "floating", "block", 1),
        ("opaque", "vendor-clock", "review", 3),
        ("absent-entry", "missing", "check-failed", 2),
        ("timeout", "fixed", "check-failed", 2),
    ]:
        doc = dict(
            policy,
            entries={
                entry: policy["entries"].get(
                    entry, "Shop.Core::M:Shop.Core.Orders.DoesNotExist"
                )
            },
        )
        path = work / (label + ".yaml")
        path.write_text(yaml.safe_dump(doc))
        cmd = [sys.executable, HERE / "pr_gate.py", path]
        if label == "timeout":
            cmd += ["--timeout", "0"]
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=270)
        row = json.loads(result.stdout)
        if (
            row["status"] != expected
            or result.returncode != rc
            or (label == "timeout" and row.get("reason") != "timeout")
        ):
            raise ValueError((label, result.returncode, row))
        rows.append(dict(case=label, exit=result.returncode, **row))
        print(rows[-1], flush=True)
    return rows


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        rows = exercise(Path(tmp))
    target = HERE / "results/pr.json"
    content = json.dumps(rows, indent=2) + "\n"
    if sys.argv[1:] == ["--write"]:
        target.write_text(content)
    elif target.read_text() != content:
        raise ValueError("PR evidence drift")
