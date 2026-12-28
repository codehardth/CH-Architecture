"""Run the installed gate against local Git history and a deliberately dirty checkout."""
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET


def exercise(app, feed, major):
    version = json.loads((feed / "manifest.json").read_text())["version"]
    env = dict(os.environ, HOME=str(app / "home"), DOTNET_CLI_HOME=str(app / "home"),
               NUGET_PACKAGES=str(app / "cache"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args, code=0):
        result = subprocess.run(args, cwd=app, env=env, capture_output=True, text=True, timeout=360)
        if result.returncode != code:
            raise AssertionError((args, result.returncode, result.stdout[-1500:], result.stderr[-600:]))
        return result.stdout

    assert run("dotnet", "--version").startswith(f"{major}.0.")
    sources = ET.Element("configuration")
    packages = ET.SubElement(sources, "packageSources")
    ET.SubElement(packages, "clear")
    ET.SubElement(packages, "add", key="product", value=str(feed))
    ET.ElementTree(sources).write(app / "NuGet.Config")
    run("dotnet", "tool", "install", "CH.Architecture", "--tool-path", "tools", "--version", version)
    tool = app / "tools/ch-arch"
    def git(*args):
        return run("git", *args).strip()

    git("init", "-q")
    git("config", "user.name", "Gate test")
    git("config", "user.email", "gate@example.invalid")
    git("config", "core.autocrlf", "false")
    (app / ".gitignore").write_text("/tools/\n/cache/\n/home/\n**/obj/\n**/bin/\n")

    def commit(message):
        git("add", "-A")
        git("commit", "-qm", message)
        return git("rev-parse", "HEAD")

    def gate(base, *args, code=0, counts=None, head=None):
        selected = ["--head", head] if head else []
        data = json.loads(run(tool, "gate", "--base", base, *selected, *args, "--format", "json", code=code))
        assert data["operation"] == "gate" and data["exit"] == code, data
        assert data["status"] == ["pass", "block", "check-failed", "review"][code], data
        if code == 2:
            assert not data["covered"] and data["diagnostics"], data
            assert "gate" not in data
        else:
            result = data["gate"]
            assert result["base"] == base and result["head"] == (head or git("rev-parse", "HEAD")), result
            assert result["total"] == dict(zip(("existing", "added", "resolved"), counts)), data
            assert len(data["diagnostics"]) == counts[1]
        return data

    template = f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup></Project>'

    def reference(target):
        return template.replace("</Project>", f'<ItemGroup><ProjectReference Include="{target}" /></ItemGroup></Project>')

    domain = app / "Domain"
    domain.mkdir()
    core = domain / "Core.csproj"
    store = app / "Store.csproj"
    core.write_text(reference("../Store.csproj"))
    store.write_text(template)
    (app / "Shop.slnx").write_text('<Solution><Project Path="Domain/Core.csproj"/><Project Path="Store.csproj"/></Solution>')
    options = ["--policy", "solution rules.yaml"]
    run(tool, "init", "--template", "solution", "--solution", "Shop.slnx", *options)
    first = commit("Existing forbidden edge")
    for invalid in ("main", "--help", first[:8], "0" * 40, git("rev-parse", "HEAD^{tree}")):
        assert gate(invalid, *options, code=2)["diagnostics"][0]["id"] == "GATE001"
    for invalid in ([], ["--base", first, "--accept-new"], ["--base", first, "--baseline", "fake.json"],
                    ["--base", first, "--base", first]):
        assert "CLI001" in run(tool, "gate", *invalid, code=2)
    link = app / "link"
    link.symlink_to("Store.csproj")
    commit("Unsupported link")
    assert gate(first, *options, code=2)["diagnostics"][0]["id"] == "GATE001"
    link.unlink()
    store.write_text(reference("Domain/Core.csproj"))
    loop = commit("New edge and cycle")
    graph = gate(first, *options, code=1, counts=(1, 3, 0))
    assert sorted(d["id"] for d in graph["diagnostics"]) == ["AR002", "AR002", "AR004"]
    assert graph["policy"] == options[1]
    store.write_text(template)
    fixed = commit("Break cycle")
    assert "3 resolved" in run(tool, "gate", "--base", loop, *options)
    store.write_text("<Project>")
    broken = commit("Broken project file")
    for bad, good, stage in [(broken, fixed, "base"), (fixed, broken, "head")]:
        failed = gate(bad, *options, head=good, code=2)
        failure, = failed["diagnostics"]
        assert failure["id"] == "AR006" and stage in failure["message"], failed
    print("Git inputs, graph additions, cycle repair and incomplete scans passed", flush=True)

    store.write_text(template)
    core.write_text(template)
    source = domain / "เวลา.cs"
    clock = "System.DateTime.UtcNow.Day"
    original = "public class Clock { public int Day() => " + clock + "; }"
    source.write_text(original)
    run(tool, "init", "--template", "fcis", "--project", "Domain/Core.csproj")
    policy = app / "architecture.yaml"
    trusted = policy.read_bytes()
    (app / ".gitattributes").write_text("Domain/*.cs export-ignore\n")
    (app / "strict.yaml").write_bytes(trusted.replace(b"review", b"block"))
    base = commit("Existing clock read")
    policy.write_bytes(trusted.replace(b"review", b"block"))
    commit("Policy drift")
    assert gate(base, code=2)["diagnostics"][0]["id"] == "GATE002"
    policy.write_bytes(trusted)
    source.write_text("\n\n" + original)
    shifted = commit("Only move the finding")
    unchanged = gate(base, counts=(1, 0, 0))
    assert unchanged["gate"]["baseStatus"] == unchanged["gate"]["headStatus"] == "block"
    source.write_text(original.replace(clock, clock + " + " + clock))
    # Even a valid, freshly accepted PR baseline must not mask a new occurrence.
    run(tool, "baseline", "create")
    duplicate = commit("Duplicate clock read and accept it locally")
    source.write_text("public class Clean {}")
    git("add", "Domain")
    policy.write_text("invalid working tree")
    (domain / "Untracked.cs").write_text("invalid")
    # baseline create builds in the checkout. The subsequent gate must leave those files intact.
    def build_outputs():
        return {f: (f.stat().st_mtime_ns, f.stat().st_size)
                for name in ("bin", "obj") for f in (domain / name).rglob("*")}

    outputs = build_outputs()
    state = git("status", "--porcelain")
    report = gate(base, code=1, counts=(1, 1, 0))
    issue, = report["diagnostics"]
    assert issue["id"] == "FC012" and issue["file"] == "Domain/เวลา.cs" and issue["line"] == 1
    assert "anchor" not in issue
    assert git("status", "--porcelain") == state and git("rev-parse", "HEAD") == duplicate
    assert policy.read_text() == "invalid working tree" and source.read_text() == "public class Clean {}"
    assert build_outputs() == outputs and not (app / "obj").exists()
    print("Line shifts, forged allowance, repeated findings and dirty checkout passed", flush=True)

    policy.write_bytes(trusted)
    (domain / "Untracked.cs").unlink()
    source.write_text(original[:-1] + " public int Invoke(System.Func<int> f) => f(); }")
    review = commit("Warning beside an old error")
    warning = gate(shifted, code=3, counts=(1, 1, 0))
    assert warning["diagnostics"][0]["id"] == "FC012U" and warning["gate"]["headStatus"] == "block"
    blocked = gate(shifted, "--policy", "strict.yaml", code=1, counts=(1, 1, 0))
    assert blocked["diagnostics"][0]["id"] == "FC012U"
    sarif = json.loads(run(tool, "gate", "--base", shifted, "--head", duplicate, "--format", "sarif", code=1))["runs"][0]
    assert sarif["properties"]["gate"]["head"] == duplicate and sarif["properties"]["operation"] == "gate"
    assert [d["ruleId"] for d in sarif["results"]] == ["FC012"]
    assert sarif["results"][0]["locations"][0]["physicalLocation"]["region"]["startLine"] == 1
    assert sarif["invocations"][0]["exitCode"] == 1
    source.write_text("public class Broken {")
    commit("Compilation failure")
    assert gate(review, code=2)["diagnostics"][0]["id"] == "AR006"
    print(f"SDK {major}, {version} review, explicit head, SARIF and compiler failure passed", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch gate ") as temp:
        exercise(Path(temp), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
