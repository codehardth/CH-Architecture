"""Exercise the installed CLI and the opt-in hooks without calling a hosted agent."""
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

ENG = Path(__file__).resolve().parents[2] / "eng"


def exercise(root, feed):
    version = json.loads((feed / "manifest.json").read_bytes())["version"]
    app = root / "consumer"
    app.mkdir()
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="product", value=str(feed.resolve()))
    ET.ElementTree(config).write(app / "NuGet.Config", encoding="utf-8")
    tool = root / "tools/ch-arch"
    hook = [sys.executable, ENG / "ch_agent.py"]
    env = dict(os.environ, PATH=str(tool.parent) + os.pathsep + os.environ["PATH"])

    def run(*args, code=0):
        result = subprocess.run(args, cwd=app, env=env, capture_output=True, text=True, timeout=600)
        assert result.returncode == code, (args, result.returncode, result.stdout[-1800:], result.stderr[-600:])
        return result.stdout

    def commit():
        run("git", "add", "-A")
        run("git", "-c", "user.name=Agent", "-c", "user.email=test@example.invalid", "commit", "-qm", "test")
        return run("git", "rev-parse", "HEAD").strip()

    run("dotnet", "tool", "install", "--tool-path", tool.parent, "CH.Architecture", "--version", version)
    run("git", "init", "-q")
    (app / ".gitignore").write_text("bin/\nobj/\n")
    project = app / "Core.csproj"
    project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
                       '</PropertyGroup></Project>')
    (app / "Shop.slnx").write_text('<Solution><Project Path="Core.csproj"/></Solution>')
    source = app / "Order.cs"
    original = "public class Order { public int Day() => System.DateTime.UtcNow.Day; }"
    source.write_text(original)
    run(tool, "init", "--template", "fcis")
    run(tool, "init", "--template", "solution", "--solution", "Shop.slnx", "--policy", "solution.yaml")
    assert "NEXT_ACTION: DONE" in run(*hook, "fast")
    llm = ["--format", "llm"]
    for invalid in (["baseline", "create"], ["baseline", "update", "--accept-new"], ["validate"],
                    ["check", "--max-items", "0"], ["check", "--max-items", "101"],
                    ["gate", "--protect", "debt.json", "--base", "0" * 40],
                    ["gate", "--guardrails", "--protect", "../debt.json"]):
        assert "STOP_CHECK_FAILED" in run(tool, *invalid, *llm, code=2)
    baseline = app / "architecture.baseline.json"
    assert not baseline.exists()
    run(tool, "baseline", "create")
    snapshot = baseline.read_bytes()
    (app / "other.json").write_text("{}")
    base = commit()
    assert "EXISTING: 1 ADDED: 0" in run(*hook, "deep")
    source.write_text(original.replace("Day;", "Day + System.DateTime.UtcNow.Day;"))
    limited = run(tool, "check", *llm, "--max-items", "1", code=1)
    assert limited == run(tool, "check", *llm, "--max-items", "1", code=1)
    assert "SHOWN: 1/2 TRUNCATED: true" in limited and chr(27) not in limited
    assert 'Code: "System.DateTime.UtcNow"' in limited and "Fix: " in limited
    added = run(tool, "baseline", "diff", *llm, code=1)
    assert "EXISTING: 1 ADDED: 1" in added and added.count("[ERROR] FC012 ") == 1
    assert added.endswith("NEXT_ACTION: FIX_CODE\n")
    assert baseline.read_bytes() == snapshot
    print("Bounded output, repeatability, guidance and occurrence-aware diff passed", flush=True)

    source.write_text(original[:-1] + " public int Invoke(System.Func<int> f) => f(); }")
    warning = run(tool, "baseline", "diff", *llm, code=1)
    assert "WARNINGS: 1 UNRESOLVED: 1" in warning and "SHOWN: 0/1" in warning
    assert warning.endswith("NEXT_ACTION: REQUEST_HUMAN_REVIEW\n")
    repair = [sys.executable, "-c", "raise SystemExit(42)"]
    assert "[WARNING] FC012U" in run(*hook, "deep", "--repair", *repair, code=1)
    source.write_text(original)
    (app / "other.json").unlink()
    (app / ".editorconfig").write_text("root=true\n")
    (app / "Directory.Build.props").write_text("<Project/>")
    (app / ".github/workflows").mkdir(parents=True)
    (app / ".github/workflows/a.yml").write_text("# edited\n")
    (app / "Review.cs").write_text("# pragma warning disable FC012\n")
    (app / "Suppress.cs").write_text("// [SuppressMessageAttribute] requires inspection\n")
    baseline.write_text("{}")
    project.write_text(project.read_text() + "\n")
    head = commit()
    (app / "Review.cs").unlink()
    gate = ["gate", "--base", base, "--head", head]
    assert "NEXT_ACTION: DONE" in run(tool, *gate, *llm)
    protected = ["--guardrails", "--protect", "other.json"]
    report = run(tool, *gate, *protected, "--format", "json", code=3)
    changes = json.loads(report)
    assert changes["gate"]["total"]["added"] == 0
    assert sorted(d["id"] for d in changes["diagnostics"]) == ["GATE004"] * 6 + ["GATE005"] * 2, report
    (app / "gate.json").write_text(report)
    (app / "team.json").write_text(json.dumps(dict(schema="ch.architecture.team/1", reports=[
        dict(repository="test/consumer", revision=head, file="gate.json")])))
    run(tool, "dashboard", "--input", "team.json", "--format", "json", code=3)
    ci = run(*hook, "ci", "--base", base, "--head", head, "--protect", "other.json", code=3)
    assert "PROTECTED_CHANGES: 8" in ci and "REQUEST_HUMAN_REVIEW" in ci
    assert 'GATE005 "Review.cs"' in ci
    print("Unresolved review, committed control changes, suppression and dashboard import passed", flush=True)


def retries(root):
    # Use a deterministic CLI stand-in to test orchestration without paying for repeated builds.
    hook = [sys.executable, ENG / "ch_agent.py", "deep"]
    (root / "architecture.yaml").write_text("original")
    (root / "architecture.baseline.json").write_text("{}")
    tool = root / "scan"
    tool.write_text("""#!/usr/bin/env python3
from pathlib import Path
fixed = Path("fixed").exists()
print("CH-ARCH: PASS exit=0 scope=baseline-diff" if fixed else "CH-ARCH: ADDITIONS exit=1 scope=baseline-diff")
print("NEXT_ACTION: DONE" if fixed else "NEXT_ACTION: FIX_CODE")
raise SystemExit(0 if fixed else 1)
""")
    tool.chmod(0o755)
    script = """import sys
from pathlib import Path
assert sys.stdin.read().endswith("NEXT_ACTION: FIX_CODE\\n")
with Path("attempts").open("a") as log:
    log.write("x")
"""

    def attempt(body, code, count):
        log = root / "attempts"
        log.unlink(missing_ok=True)
        proc = subprocess.run([*hook, "--tool", tool, "--repair", sys.executable, "-c", script + body],
                              cwd=root, capture_output=True, timeout=60)
        assert proc.returncode == code and log.read_text() == "x" * count, proc
        return proc.stdout

    assert attempt("", 1, 3).count(b"NEXT_ACTION: FIX_CODE") == 4
    assert attempt('Path("fixed").touch()', 0, 1).endswith(b"NEXT_ACTION: DONE\n")
    (root / "fixed").unlink()
    attempt('raise SystemExit(1)', 2, 1)
    attempt('Path("architecture.yaml").write_text("edited")', 2, 1)
    print("Retry cap, successful recheck, command failure and policy edits passed", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory() as folder:
        retries(Path(folder))
        exercise(Path(folder), Path(sys.argv[1]))
