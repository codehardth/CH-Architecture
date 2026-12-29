"""Run the installed gate against local Git history and a deliberately dirty checkout."""
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from html_report import Page


def exercise(app, feed, major):
    version = json.loads((feed / "manifest.json").read_text())["version"]
    env = dict(os.environ, HOME=str(app / "home"), DOTNET_CLI_HOME=str(app / "home"),
               NUGET_PACKAGES=str(app / "cache"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args, code=0, cwd=app, **extra):
        result = subprocess.run(args, cwd=cwd, env=dict(env, **extra), capture_output=True, text=True, timeout=360)
        if result.returncode != code:
            raise AssertionError((args, result.returncode, result.stdout[-1500:], result.stderr[-600:]))
        return result.stdout

    assert run("dotnet", "--version").startswith(f"{major}.0.")
    sources = ET.Element("configuration")
    packages = ET.SubElement(sources, "packageSources")
    ET.SubElement(packages, "clear")
    ET.SubElement(packages, "add", key="product", value=str(feed))
    ET.SubElement(packages, "add", key="extra", value=str(app / "extra"))
    (app / "extra").mkdir()
    # Its props file adds a project reference that is visible only after a restore.
    with ZipFile(app / "extra/Inject.1.0.0.nupkg", "w") as package:
        package.writestr("Inject.nuspec", '<package><metadata><id>Inject</id><version>1.0.0</version>'
                         '<authors>test</authors><description>test</description></metadata></package>')
        package.writestr("build/Inject.props", '<Project><ItemGroup><ProjectReference '
                         'Include="$(MSBuildProjectDirectory)/Domain/Core.csproj" /></ItemGroup></Project>')
    ET.ElementTree(sources).write(app / "NuGet.Config")
    run("dotnet", "tool", "install", "CH.Architecture", "--tool-path", "tools", "--version", version)
    tool = app / "tools/ch-arch"
    def git(*args):
        return run("git", *args).strip()

    git("init", "-q")
    git("config", "user.name", "Gate test")
    git("config", "user.email", "gate@example.invalid")
    git("config", "core.autocrlf", "false")
    (app / ".gitignore").write_text("/tools/\n/cache/\n/home/\n/extra/\n/shallow/\n**/obj/\n**/bin/\n")

    def commit(message):
        git("add", "-A")
        git("commit", "-qm", message)
        return git("rev-parse", "HEAD")

    def gate(base, *args, code=0, counts=None, head=None, start=None, moved=0, drift=False):
        selected = ["--head", head] if head else []
        data = json.loads(run(tool, "gate", "--base", base, *selected, *args, "--format", "json", code=code))
        assert data["operation"] == "gate" and data["exit"] == code, data
        assert data["status"] == ["pass", "block", "check-failed", "review"][code], data
        if code == 2:
            assert not data["covered"] and data["diagnostics"], data
            assert "gate" not in data
        else:
            result = data["gate"]
            assert result["base"] == (start or base) and result["requestedBase"] == base and result["head"] == (head or git("rev-parse", "HEAD")), result
            assert result["total"] == dict(zip(("existing", "added", "resolved"), counts)), data
            assert result["moved"] == moved and result["policyChanged"] == drift, data
            assert len(data["diagnostics"]) == counts[1] + drift
            assert not drift or data["diagnostics"][0]["id"] == "GATE003"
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
    page = Page(run(tool, "gate", "--base", first, *options, "--format", "html", code=1))
    assert page.doc == graph and first in page.visible and loop in page.visible and "comparison" in page.ids
    store.write_text(template)
    fixed = commit("Break cycle")
    assert "3 resolved" in run(tool, "gate", "--base", loop, *options)
    store.write_text("<Project>")
    broken = commit("Broken project file")
    store.write_text(template)
    repaired = commit("Repair project file")
    for start, end, stage in [(broken, repaired, "base"), (fixed, broken, "head")]:
        failed = gate(start, *options, head=end, code=2)
        failure, = failed["diagnostics"]
        assert failure["id"] == "AR006" and stage in failure["message"], failed

    def package(name):
        return template.replace("</Project>", f'<ItemGroup><PackageReference Include="{name}" Version="1.0.0" /></ItemGroup></Project>')

    # The package closes a cycle that is invisible without a restore. NuGet still restores it, since the
    # reference appears only afterwards. A package that cannot be restored leaves the graph unknown.
    store.write_text(package("Inject"))
    commit("Reference from a package")
    assert "AR004" in [d["id"] for d in gate(repaired, *options, code=1, counts=(1, 3, 0))["diagnostics"]]
    store.write_text(package("Missing.Package"))
    commit("Unavailable package")
    failure, = gate(repaired, *options, code=2)["diagnostics"]
    assert "Package restore failed" in failure["message"] and "Missing.Package" in failure["message"], failure
    store.write_text(template)
    commit("Drop the package")

    # A new project and its policy entry must share one commit.
    (app / "New.csproj").write_text(template)
    shop = app / "Shop.slnx"
    shop.write_text(shop.read_text().replace("</Solution>", '<Project Path="New.csproj"/></Solution>'))
    rules = app / options[1]
    rules.write_text(rules.read_text() + '  - project: "New.csproj"\n    allowProjects: []\n')
    grown = commit("Add a project")
    gate(repaired, *options, code=3, counts=(1, 0, 0), drift=True)
    (app / "New.csproj").write_text(reference("Store.csproj"))
    commit("Forbidden edge from the new project")
    gate(repaired, *options, code=1, counts=(1, 1, 0), drift=True)
    gate(grown, *options, code=1, counts=(1, 1, 0))
    print("Git inputs, graph additions, restore, new project, cycle repair and incomplete scans passed", flush=True)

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
    gone = first
    commit("Policy drift")
    gate(base, code=3, counts=(1, 0, 0), drift=True)
    missing = gate(gone, code=2)["diagnostics"][0]
    assert missing["id"] == "GATE002" and "Missing architecture.yaml" in missing["message"], missing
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
    assert "anchor" not in issue and "clock" not in issue and "site" not in issue
    assert issue["guidance"]["member"] == "Clock.Day()" and issue["guidance"]["operation"] == "System.DateTime.UtcNow"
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
    guide = warning["diagnostics"][0]["guidance"]
    assert guide["category"] == "unresolved-call" and guide["operation"] == "System.Func<int>.Invoke()"
    assert blocked["diagnostics"][0]["guidance"] == guide
    sarif = json.loads(run(tool, "gate", "--base", shifted, "--head", duplicate, "--format", "sarif", code=1))["runs"][0]
    assert sarif["properties"]["gate"]["head"] == duplicate and sarif["properties"]["operation"] == "gate"
    assert [d["ruleId"] for d in sarif["results"]] == ["FC012"]
    assert sarif["results"][0]["properties"]["guidance"] == issue["guidance"]
    assert sarif["results"][0]["locations"][0]["physicalLocation"]["region"]["startLine"] == 1
    assert sarif["invocations"][0]["exitCode"] == 1

    # A refactor that changes only the file or only the member moves a finding. Another operation is new.
    origin = git("symbolic-ref", "--short", "HEAD")
    source.write_text(original)
    before = commit("Before refactoring")
    git("mv", "Domain/เวลา.cs", "Domain/Clock.cs")
    commit("Rename the file")
    gate(before, counts=(0, 0, 0), moved=1)
    renamed = domain / "Clock.cs"
    renamed.write_text(original.replace("Day()", "Day(int offset)"))
    commit("Change the file and the signature")
    gate(before, code=1, counts=(0, 1, 1))
    git("mv", "Domain/Clock.cs", "Domain/เวลา.cs")
    commit("Change only the signature")
    gate(before, counts=(0, 0, 0), moved=1)
    source.write_text(original.replace("Day()", "Day(int offset)").replace(clock, clock + " + " + clock))
    commit("Move one and add one")
    gate(before, code=1, counts=(0, 1, 0), moved=1)
    source.write_text(original.replace("UtcNow", "Now"))
    commit("Swap the operation")
    gate(before, code=1, counts=(0, 1, 1))

    # The base branch fixed the finding and changed the policy after this branch started.
    git("checkout", "-q", "-b", "stale", before)
    (domain / "Pure.cs").write_text("public class Pure {}")
    stale = commit("Unrelated work")
    git("checkout", "-q", "-b", "ahead", before)
    source.write_text("public class Clean {}")
    policy.write_bytes(trusted + b"# note\n")
    ahead = commit("Fix on the base branch")
    gate(ahead, head=stale, start=before, counts=(1, 0, 0))
    assert "merge base" in run(tool, "gate", "--base", ahead, "--head", stale)
    orphan = git("commit-tree", "-m", "unrelated", git("rev-parse", stale + "^{tree}"))
    assert "No common commit" in gate(orphan, head=stale, code=2)["diagnostics"][0]["message"]
    run("git", "clone", "-q", "--depth", "1", "--branch", "stale", app.as_uri(), "shallow")
    message = run(tool, "gate", "--base", ahead, code=2, cwd=app / "shallow")
    assert "GATE001" in message and "fetch-depth: 0" in message, message
    # Git's own test switch for a repository that belongs to another user.
    # A runner-wide safe.directory=* would authorize even the simulated foreign owner.
    # Reset the allowlist only for this subprocess. Keep Git's ownership check enabled.
    message = run(tool, "gate", "--base", ahead, "--head", stale, code=2,
                  GIT_TEST_ASSUME_DIFFERENT_OWNER="1", GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull,
                  GIT_CONFIG_COUNT="1", GIT_CONFIG_KEY_0="safe.directory", GIT_CONFIG_VALUE_0="")
    assert "dubious ownership" in message, message
    git("checkout", "-q", "stale")
    (domain / "Words.cs").write_text("public partial class Words { [System.Text.RegularExpressions.GeneratedRegex(\"a+b\")] "
        "public static partial System.Text.RegularExpressions.Regex Find(); }")
    commit("Generated code")
    generated, = gate(stale, code=3, counts=(1, 1, 0))["diagnostics"]
    assert generated["id"] == "FC012G" and generated["file"].startswith("Domain/obj/"), generated
    assert generated["file"].endswith("RegexGenerator.g.cs")
    print("Refactors, stale branches, Git errors and generated paths passed", flush=True)

    git("checkout", "-q", origin)
    source.write_text("public class Broken {")
    commit("Compilation failure")
    assert gate(review, code=2)["diagnostics"][0]["id"] == "AR006"
    print(f"SDK {major}, {version} review, explicit head, SARIF and compiler failure passed", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch gate ") as temp:
        exercise(Path(temp), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
