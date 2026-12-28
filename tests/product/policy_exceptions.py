"""Exercise both exception scopes using the installed packages and committed gate snapshots."""
from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

from html_report import Page


def exercise(app, feed, major):
    env = dict(os.environ, HOME=str(app / "home"), DOTNET_CLI_HOME=str(app / "home"),
               NUGET_PACKAGES=str(app / "cache"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args, code=0):
        result = subprocess.run(args, cwd=app, env=env, capture_output=True, text=True, timeout=300)
        assert result.returncode == code, (args, result.returncode, result.stdout[-1200:], result.stderr[-500:])
        return result.stdout

    tool = app / "tools/ch-arch"
    version = json.loads((feed / "manifest.json").read_bytes())["version"]
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="product", value=str(feed))
    ET.ElementTree(config).write(app / "NuGet.Config")
    assert run("dotnet", "--version").startswith(f"{major}.0.")
    run("dotnet", "tool", "install", "CH.Architecture", "--tool-path", "tools", "--version", version)

    def cli(*args, code=0):
        doc = json.loads(run(tool, *args, "--format", "json", code=code))
        assert doc["exit"] == code, doc
        return doc

    project, target = "Domain/Core.csproj", "Store/Store.csproj"
    policy = app / "architecture.yaml"
    template = f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup></Project>'

    def write(name, other=None):
        path = app / name
        path.parent.mkdir(exist_ok=True)
        ref = f'<ItemGroup><ProjectReference Include="../{other}" /></ItemGroup>' if other else ""
        path.write_text(template.replace("</Project>", ref + "</Project>"))

    def configure(doc, *entries):
        policy.write_text(json.dumps(dict(doc, exceptions=entries), ensure_ascii=False, indent=2))

    write(project, target)
    write(target)
    (app / "Shop.slnx").write_text(f'<Solution><Project Path="{project}"/><Project Path="{target}"/></Solution>')
    graph = dict(version=1, profile="solution", solution="Shop.slnx",
                 projects=[dict(project=p, allowProjects=[]) for p in (project, target)])
    edge = dict(rule="AR004", project=project, target=target, reason='รอย้ายระบบ </script> & "CH-42"', expires="9999-12-31")
    today = datetime.now(timezone.utc).date()
    configure(graph, dict(edge, expires=today.isoformat()))
    assert cli("validate")["exceptions"][0]["status"] == "configured"
    assert not (app / "Domain/obj").exists()
    expired = dict(edge, expires=(today - timedelta(days=1)).isoformat())
    for invalid, rule in [(expired, "SPEC008"), (dict(edge, expires="2030-02-29"), "SPEC004"),
                          (dict(edge, project=target), "SPEC004"), (dict(edge, target="*.csproj"), "SPEC004"),
                          (dict(edge, rule="AR002"), "SPEC004"), (dict(edge, reason="  "), "SPEC004")]:
        configure(graph, invalid)
        error, = cli("validate", code=2)["diagnostics"]
        assert error["id"] == rule and error["line"] > 0 and error["file"] == policy.name
    configure(graph, edge, dict(edge, reason="Different reason"))
    assert cli("validate", code=2)["diagnostics"][0]["id"] == "SPEC006"
    configure(graph, edge)
    checked = cli("check")
    applied, = checked["exceptions"]
    assert checked["diagnostics"] == [] and applied["status"] == "applied"
    assert applied["finding"]["id"] == "AR004" and "anchor" not in applied["finding"]
    assert edge["reason"] in run(tool, "check")
    page = Page(run(tool, "check", "--format", "html"))
    assert page.doc == checked and edge["reason"] in page.visible
    sarif = json.loads(run(tool, "check", "--format", "sarif"))["runs"][0]
    assert sarif["properties"]["exceptions"] == [applied] and sarif["results"] == []
    assert cli("baseline", "create")["exceptions"] == [applied]
    snapshot = app / "architecture.baseline.json"
    saved = snapshot.read_bytes()
    assert not json.loads(saved)["findings"]
    configure(graph, expired, dict(expired, project=target, target=project))
    stale = cli("validate", code=2)["diagnostics"]
    assert [d["id"] for d in stale] == ["SPEC008", "SPEC008"] and stale[0]["line"] < stale[1]["line"]
    configure(graph, expired)
    for args in [("check",), ("baseline", "diff"), ("baseline", "update", "--accept-new")]:
        failed = cli(*args, code=2)
        assert failed["diagnostics"][0]["id"] == "SPEC008" and failed["covered"] == []
        assert snapshot.read_bytes() == saved
    write(target, project)
    configure(graph, edge)
    assert sorted(d["id"] for d in cli("check", code=1)["diagnostics"]) == ["AR002", "AR004"]
    write(target)
    print("UTC expiry, exact edge, cycles, evidence and baseline write protection passed", flush=True)

    run("git", "init", "-q")

    def commit(message):
        run("git", "add", project, target, "Shop.slnx", policy.name, "NuGet.Config")
        run("git", "-c", "user.name=Tests", "-c", "user.email=tests@example.invalid", "commit", "-qm", message)
        return run("git", "rev-parse", "HEAD").strip()

    active = commit("Temporary exception")
    configure(graph, expired)
    old = commit("Expired exception")
    assert cli("gate", "--base", old, code=2)["diagnostics"][0]["id"] == "SPEC008"
    configure(graph)
    commit("Remove allowance without fixing the reference")
    blocked = cli("gate", "--base", old, code=1)
    assert blocked["gate"]["total"]["added"] == 1
    assert [d["id"] for d in blocked["diagnostics"]] == ["GATE003", "AR004"]
    write(project)
    configure(graph, dict(edge, reason="Reviewed extension"))
    commit("Repair reference and edit policy")
    reviewed = cli("gate", "--base", active, code=3)
    assert reviewed["exceptions"][0]["status"] == "unused" and reviewed["gate"]["policyChanged"]
    print("Unchanged expiry, historical repair, policy drift and unused permissions passed", flush=True)

    policy.unlink()
    snapshot.unlink()
    write(project, target)
    source = app / "Domain/Quote.cs"
    source.write_text("public class Quote { public int Read(System.Func<int> f) => f(); }")
    run(tool, "init", "--template", "fcis", "--project", project)
    core = dict(version=1, profile="fcis-core", project=project, unresolved="block", dependencies=dict(allowProjects=[]))
    configure(core, edge)
    cli("baseline", "create")
    key, = [f["key"] for f in json.loads(snapshot.read_bytes())["findings"]]
    assert key.pop("severity") == "warning" and key["rule"] == "FC012U"
    warning = dict(key, project=project, reason="Callback reviewed", expires="9999-12-31")
    configure(core, edge, warning)
    assert [e["status"] for e in cli("check")["exceptions"]] == ["applied", "applied"]
    assert cli("baseline", "diff")["total"]["resolved"] == 1
    source.write_text('''#line 77 "Mapped.cs"
public class Quote { public int Read(System.Func<int> f) => f() + f() + System.DateTime.UtcNow.Day; }''')
    blocked = cli("check", code=1)
    assert sorted(d["id"] for d in blocked["diagnostics"]) == ["FC012", "FC012U"]
    assert blocked["exceptions"][1]["finding"]["file"] == "Domain/Quote.cs"
    page = Page(run(tool, "check", "--format", "html", code=1))
    assert "Review the diagnostics below." in page.visible
    # An ordinary build reads the policy as text. A reason must not turn its errors into information.
    configure(core, edge, dict(warning, reason="Until we use profile: pragmatic"))
    assert "error FC012:" in run("dotnet", "build", project, "-c", "Release", "-nodeReuse:false", code=1)
    configure(core, dict(warning, rule="FC012"))
    assert cli("validate", code=2)["diagnostics"][0]["id"] == "SPEC004"
    configure(core, edge, dict(warning, subject="M:Other.Read"))
    source.write_text("public class Quote { public int Read(System.Func<int> f) => f(); }")
    assert cli("check", code=1)["exceptions"][1]["status"] == "unused"
    # A documentation ID uses an asterisk for a pointer. A wildcard is still refused.
    path = app / project
    managed = path.read_text()
    path.write_text(managed.replace("<TargetFramework>", "<AllowUnsafeBlocks>true</AllowUnsafeBlocks><TargetFramework>"))
    source.write_text("public class Quote { public unsafe int Read(System.Func<int> f, int* p) => f(); }")
    configure(core, edge, dict(warning, subject="M:Quote.Read(System.Func{System.Int32},System.Int32*)"))
    assert [e["status"] for e in cli("check")["exceptions"]] == ["applied", "applied"]
    configure(core, edge, dict(warning, subject="M:Quote.*"))
    assert cli("validate", code=2)["diagnostics"][0]["id"] == "SPEC004"
    path.write_text(managed)
    print("Core scope, multiplicity, physical identity and non-waivable effects passed", flush=True)

    # Build a real generator against the SDK compiler. Neither it nor its generated findings
    # are accepted by assembly name. Only this exact set of operations qualifies.
    generator = app / "Generator/PriceGenerator.csproj"
    generator.parent.mkdir()
    generator.write_text(template.replace("</Project>", """
      <ItemGroup><Reference Include="Microsoft.CodeAnalysis"
        HintPath="$(MSBuildToolsPath)/Roslyn/bincore/Microsoft.CodeAnalysis.dll" /></ItemGroup>
    </Project>"""))
    generator.with_suffix(".cs").write_text("""
using Microsoft.CodeAnalysis;
[Generator]
public class PriceGenerator : IIncrementalGenerator {
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterPostInitializationOutput(c => c.AddSource("Price.g.cs",
            "public class GeneratedPrice { public int Read(System.Func<int> f) => f(); }"));
}""")
    run("dotnet", "build", generator, "-c", "Release", "-p:UseSharedCompilation=false", "-nodeReuse:false")
    original = (app / project).read_text()
    dll = f"../Generator/bin/Release/net{major}.0/PriceGenerator.dll"
    (app / project).write_text(original.replace("</Project>", f'<ItemGroup><Analyzer Include="{dll}" /></ItemGroup></Project>'))
    source.write_text("public class Quote { public int Value; public void Set(int n) { Value = n; } }")
    pragmatic = dict(core, purity=dict(profile="pragmatic", entities=["Quote"]))
    configure(pragmatic, edge)
    cli("baseline", "create", "--baseline", "entities.json")
    keys = [f["key"] for f in json.loads((app / "entities.json").read_bytes())["findings"]]
    assert sorted(k["rule"] for k in keys) == ["FC012G", "FC012M"], keys
    entries = [dict(project=project, reason="Reviewed", expires=edge["expires"],
                    **{field: k[field] for field in ("rule", "file", "subject", "detail")}) for k in keys]
    configure(pragmatic, edge, *entries)
    report = cli("check")
    assert all(e["status"] == "applied" for e in report["exceptions"])
    assert report["generated"][0]["accepted"] is False and report["purity"]["profile"] == "pragmatic"
    configure(pragmatic, edge, *(dict(e, detail="a" * 64) for e in entries))
    assert sorted(d["id"] for d in cli("check", code=1)["diagnostics"]) == ["FC012G", "FC012M"]
    print("Exact entity writes and generated evidence passed", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch exceptions ") as folder:
        exercise(Path(folder), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
