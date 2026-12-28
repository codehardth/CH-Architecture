"""Check baseline behavior using an isolated installation and real compiler evidence."""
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
        result = subprocess.run(args, cwd=app, env=env, capture_output=True, text=True, timeout=180)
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
    project = app / "Domain/Core.csproj"
    project.parent.mkdir()
    template = f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup></Project>'
    project.write_text(template)
    source = project.parent / "Time.cs"
    snapshot = app / "architecture.baseline.json"
    clock = "System.DateTime.UtcNow.Day"
    original = "public static class Time { public static int Read() => " + clock + "; }"
    source.write_text(original)
    run(tool, "init", "--template", "fcis", "--project", "Domain/Core.csproj")

    def baseline(action, *args, code=0, counts=None):
        data = json.loads(run(tool, "baseline", action, *args, "--format", "json", code=code))
        assert data["exit"] == code, data
        if code == 2:
            assert data["status"] == "check-failed" and data["operation"] == "baseline", data
        else:
            assert data["schema"] == "ch.architecture.baseline.result/1" and data["action"] == action
            assert data["total"] == dict(zip(("existing", "added", "resolved"), counts)), data
        return data

    baseline("update", code=2)
    baseline("diff", "--accept-new", code=2)
    baseline("create", "--baseline", "../other.json", code=2)
    baseline("create", "--baseline", "architecture.yaml", code=2)
    (app / "link").symlink_to(project.parent, target_is_directory=True)
    baseline("create", "--baseline", "link/rules.json", code=2)
    assert not snapshot.exists() and not (project.parent / "rules.json").exists()

    first = baseline("create", counts=(0, 1, 0))
    assert first["scanStatus"] == "block" and first["written"]
    assert first["changes"][0]["line"] == 1 and "UtcNow" in first["changes"][0]["example"]
    saved = snapshot.read_bytes()
    doc = json.loads(saved)
    assert doc["schema"] == "ch.architecture.baseline/1" and str(app) not in saved.decode()
    key = doc["findings"][0]["key"]
    assert key["file"] == "Domain/Time.cs" and "Time.Read" in key["subject"] and key["rule"] == "FC012"
    baseline("create", code=2)
    (app / "shortcut.json").symlink_to(snapshot)
    baseline("update", "--baseline", "shortcut.json", code=2)
    assert snapshot.read_bytes() == saved
    plain = json.loads(run(tool, "check", "--format", "json", code=1))
    assert plain["status"] == "block" and "anchor" not in plain["diagnostics"][0]
    source.write_text('\n\n#line 300 "Other.cs"\n' + original)
    assert not baseline("update", counts=(1, 0, 0))["written"]
    mapped = json.loads(run(tool, "check", "--format", "json", code=1))
    assert mapped["diagnostics"][0]["file"].endswith("Other.cs") and mapped["diagnostics"][0]["line"] == 300
    assert snapshot.read_bytes() == saved
    print("Physical file, stable member, no-op and path checks passed", flush=True)

    source.write_text(original.replace("Read()", "Other()"))
    baseline("diff", code=1, counts=(0, 1, 1))
    source.write_text(original.replace("UtcNow", "Now"))
    baseline("update", code=1, counts=(0, 1, 1))
    assert snapshot.read_bytes() == saved
    source.write_text(original.replace(clock, clock + " + " + clock))
    assert not baseline("update", code=1, counts=(1, 1, 0))["written"]
    assert snapshot.read_bytes() == saved
    assert baseline("update", "--accept-new", counts=(1, 1, 0))["written"]
    assert json.loads(snapshot.read_bytes())["findings"] == [dict(key=key, count=2)]
    source.write_text(original)
    assert baseline("update", counts=(1, 0, 1))["written"]
    assert snapshot.read_bytes() == saved
    source.write_text("public class Invalid {")
    baseline("update", "--accept-new", code=2)
    assert snapshot.read_bytes() == saved
    print("Replacement, multiplicity, explicit acceptance, pruning and failed build passed", flush=True)

    for broken in (b"{", saved.replace(b'"schema":', b'"schema":"one","schema":'),
                   json.dumps(dict(doc, schema="future")).encode(),
                   json.dumps(dict(doc, findings=doc["findings"] * 2)).encode(),
                   json.dumps(dict(doc, findings=[dict(key=key, count=0)])).encode(),
                   json.dumps(dict(doc, findings=[None])).encode()):
        snapshot.write_bytes(broken)
        assert baseline("update", "--accept-new", code=2)["diagnostics"][0]["id"] == "CLI004"
        assert snapshot.read_bytes() == broken
    snapshot.write_bytes(saved)
    source.write_text("public class Time { public int Read(System.Func<int> f) => f(); }")
    review = baseline("diff", code=1, counts=(0, 1, 1))
    assert review["scanStatus"] == "review" and snapshot.read_bytes() == saved
    source.write_text("public class Time {}")
    assert baseline("update", counts=(0, 0, 1))["scanStatus"] == "pass"
    assert not json.loads(snapshot.read_bytes())["findings"]
    print("Malformed baseline, review and clean scan passed", flush=True)

    other = app / "Store.csproj"
    def edge(target):
        return template.replace("</Project>", f'<ItemGroup><ProjectReference Include="{target}" /></ItemGroup></Project>')

    project.write_text(edge("../Store.csproj"))
    other.write_text(edge("Domain/Core.csproj"))
    (app / "Shop.slnx").write_text('<Solution><Project Path="Domain/Core.csproj"/><Project Path="Store.csproj"/></Solution>')
    run(tool, "init", "--template", "solution", "--solution", "Shop.slnx", "--policy", "solution.yaml")
    options = ("--policy", "solution.yaml", "--baseline", "shop.json")
    graph = baseline("create", *options, counts=(0, 3, 0))
    assert sorted(c["key"]["rule"] for c in graph["changes"]) == ["AR002", "AR004", "AR004"]
    assert "3 existing" in run(tool, "baseline", "diff", *options)
    baseline("update", "--policy", "solution.yaml", "--accept-new", code=2)
    assert not json.loads(snapshot.read_bytes())["findings"]
    other.write_text(template)
    baseline("update", *options, counts=(1, 0, 2))
    assert json.loads((app / "shop.json").read_bytes())["findings"][0]["key"]["subject"] == "Store.csproj"
    print(f"SDK {major}, {version} baseline tests passed", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch baseline ") as temp:
        exercise(Path(temp), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
