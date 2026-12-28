"""Exercise real SDK solution files using only the installed product tool."""
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

from html_report import Page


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
    core, infra, shell = "Domain/Core.csproj", "IO/Store.csproj", "Web App/Api.csproj"
    members = [core, infra, shell]
    outside = "Other/Outside.csproj"
    original = f"""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup>
      <Target Name="MustNotCompile" BeforeTargets="Build"><Error Text="Unexpected build" /></Target>
    </Project>"""
    for path in [*members, outside]:
        (app / path).parent.mkdir()
        (app / path).write_text(original)
    # A direct edge may come from an import, even when no source code uses the project.
    (app / "Directory.Build.targets").write_text("""<Project>
      <ItemGroup Condition="'$(Configuration)' == 'Release' and '$(MSBuildProjectName)' == 'Api'">
        <ProjectReference Include="$(SolutionDir)../IO/Store.csproj" />
      </ItemGroup>
      <ItemGroup Condition="'$(Configuration)' == 'Debug' and '$(MSBuildProjectName)' == 'Core'">
        <ProjectReference Include="../Web App/Api.csproj" />
      </ItemGroup>
    </Project>""")

    def reference(path, target):
        (app / path).write_text(original.replace("</Project>",
            f'<ItemGroup><ProjectReference Include="../{target}" /></ItemGroup></Project>'))

    reference(infra, core)
    selected = "ci/solution rules.yaml"
    policy = app / selected
    policy.parent.mkdir()
    default = app / "architecture.yaml"
    default.write_text("version: 1\nprofile: fcis-core\nproject: Domain/Core.csproj\nunresolved: review\n")
    before = default.read_bytes()

    def report(status, *ids, command="check"):
        code = {"pass": 0, "block": 1, "check-failed": 2}[status]
        data = json.loads(run(tool, command, "--policy", selected, "--format", "json", code=code))
        assert (data["status"], data["exit"], data["policy"]) == (status, code, selected), data
        assert data["covered"] == ([] if code == 2 or command == "validate" else ["AR002", "AR004"]), data
        assert [d["id"] for d in data["diagnostics"]] == list(ids), data
        return data

    def init(solution):
        run(tool, "init", "--template", "solution", "--solution", solution, "--policy", selected)

    def set_rules(rules):
        policy.write_text(json.dumps(dict(version=1, profile="solution", solution=solution, projects=rules)))

    rules = [dict(project=shell, allowProjects=[infra]), dict(project=core, allowProjects=[]),
             dict(project=infra, allowProjects=[core])]
    for fmt in ("sln", "slnx"):
        solution = "solutions/Shop." + fmt
        run("dotnet", "new", "sln", "--format", fmt, "-n", "Shop", "-o", "solutions")
        run("dotnet", "sln", solution, "add", *members)
        policy.unlink(missing_ok=True)
        init(solution)
        generated = policy.read_text()
        assert generated.count("allowProjects: []") == 3 and default.read_bytes() == before
        assert report("pass", command="validate")["solution"] == solution
        if fmt == "sln":
            blocked = report("block", "AR004", "AR004")
            assert [d["file"] for d in blocked["diagnostics"]] == [infra, shell]
        set_rules(rules)
        edited = policy.read_bytes()
        init(solution)
        assert policy.read_bytes() == edited and default.read_bytes() == before
        passed = report("pass")
        assert passed["solution"] == solution
        assert passed["projects"] == [dict(project=core, references=[]), dict(project=infra, references=[core]),
                                      dict(project=shell, references=[infra])], passed
        print(fmt, "init, validation, direct Release references and repair passed", flush=True)

    def fails(message, *args):
        output = run(tool, *args, code=2)
        assert message in output, output
        return output

    create = ("init", "--template", "solution", "--solution")
    # An error in the selected policy must not point at the default file.
    set_rules(rules[1:])
    stale = fails(f"Missing policy for {shell}", *create, solution, "--policy", selected)
    assert f"{selected}(" in stale and "architecture.yaml" not in stale, stale
    set_rules(rules)
    policy.write_text(policy.read_text().replace('"profile": "solution"', '"profile": "solutions"'))
    typo = report("check-failed", "SPEC004", command="validate")["diagnostics"][0]
    assert "profile" in typo["message"] and "fcis-core, solution" in typo["message"], typo
    fails("Missing folder new.", *create, solution, "--policy", "new/solution.yaml")
    default.unlink()
    run(tool, *create, solution)
    fails("holds a solution policy", "init", "--template", "fcis", "--project", core)
    default.write_bytes(before)
    # People edit the generated file, so paths stay readable.
    thai = "โดเมน/R&D/แกน.csproj"
    (app / thai).parent.mkdir(parents=True)
    (app / thai).write_text(original)
    (app / "Thai.slnx").write_text(f'<Solution><Project Path="{thai.replace("&", "&amp;")}" /></Solution>')
    run(tool, *create, "Thai.slnx", "--policy", "thai.yaml")
    assert f'project: "{thai}"' in (app / "thai.yaml").read_text()
    run(tool, "check", "--policy", "thai.yaml")
    (app / "Mixed.slnx").write_text(f'<Solution><Project Path="{core}" /><Project Path="docker-compose.dcproj" /></Solution>')
    fails("docker-compose.dcproj. Every member must be a relative .csproj", *create, "Mixed.slnx", "--policy", "mixed.yaml")
    assert not (app / "mixed.yaml").exists()

    # A cycle still blocks when every individual edge is allowed.
    reference(core, shell)
    set_rules([rules[0], dict(project=core, allowProjects=[shell]), rules[2]])
    cycle = report("block", "AR002")
    assert " -> ".join([core, shell, infra, core]) in cycle["diagnostics"][0]["message"]
    set_rules(rules)
    sarif = json.loads(run(tool, "check", "--format", "sarif", "--policy", selected, code=1))["runs"][0]
    assert [r["ruleId"] for r in sarif["results"]] == ["AR004", "AR002"]
    assert sarif["properties"]["projects"] == cycle["projects"] and sarif["invocations"][0]["exitCode"] == 1
    page = Page(run(tool, "check", "--format", "html", "--policy", selected, code=1))
    assert page.doc["projects"] == cycle["projects"] and any(link.startswith("project-") for link in page.links)
    assert [issue["id"] for issue in page.doc["diagnostics"]] == ["AR004", "AR002"]
    reference(core, outside)
    text = run(tool, "check", "--policy", selected, code=1)
    assert "AR004" in text and outside in text and "3 projects" in text, text
    (app / core).write_text(original)

    for invalid, rule in [(rules[1:], "SPEC003"), (rules + [rules[0]], "SPEC006"),
                          (rules + [dict(project=outside, allowProjects=[])], "SPEC004"),
                          ([rules[0], dict(project=core, allowProjects=[outside]), rules[2]], "SPEC004")]:
        set_rules(invalid)
        report("check-failed", rule, command="validate")
    set_rules(rules)
    # Do not turn a partial graph into a pass or claim cycle coverage.
    (app / core).write_text("invalid project XML")
    report("pass", command="validate")
    broken = report("check-failed", "AR006")
    assert "projects" not in broken and broken["diagnostics"][0]["file"] == core
    (app / core).write_text(original.replace("TargetFramework", "TargetFrameworks"))
    report("check-failed", "AR006")
    (app / core).write_text(original)
    (app / solution).write_text('<Solution><Project Path="../Other/Outside.csproj"/></Solution>')
    report("check-failed", "SPEC004", command="validate")
    (app / solution).write_text("<Solution>")
    report("check-failed", "SPEC004", command="validate")
    assert default.read_bytes() == before
    assert all(not ((app / path).parent / "bin").exists() for path in members)
    print("Cycle, SARIF, external references, invalid coverage and incomplete evidence passed")


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch solution ") as temp:
        exercise(Path(temp), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
