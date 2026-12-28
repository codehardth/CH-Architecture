"""Install both packages in a fresh consumer outside the framework checkout."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

import clock_guidance
from html_report import Page


def expect(ok, detail):
    if not ok:
        raise AssertionError(detail)


def exercise(root, feed, major):
    version = json.loads((feed / "manifest.json").read_text())["version"]
    app = root / "Shop"
    app.mkdir()
    env = dict(os.environ, DOTNET_CLI_HOME=str(root / "home"), HOME=str(root / "home"),
               NUGET_PACKAGES=str(root / "cache"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args, code=0):
        result = subprocess.run(["dotnet", *args], cwd=app, env=env, capture_output=True, text=True, timeout=300)
        expect(result.returncode == code, (args, result.returncode, result.stdout[-1200:], result.stderr[-600:]))
        return result.stdout

    def cli(*args, code=0):
        return run("tool", "run", "ch-arch", *args, code=code)

    def check(status, code, rule=None):
        report = json.loads(cli("check", "--format", "json", code=code))
        expect((report["status"], report["exit"]) == (status, code), report)
        expect(report["covered"] == ([] if code == 2 else ["FC012", "FC012U"]), report)
        expect([d["id"] for d in report["diagnostics"]] == ([rule] if rule else []), report)
        return report

    sdk = run("--version").strip()
    expect(sdk.startswith(f"{major}.0."), sdk)
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="product", value=str(feed))
    ET.ElementTree(config).write(app / "NuGet.Config", encoding="utf-8")
    run("new", "tool-manifest")
    run("tool", "install", "--local", "CH.Architecture", "--version", version)
    expect(cli("--version").strip() == version, "Incorrect installed tool")
    project = app / "Shop.Core.csproj"
    project.write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup></Project>')
    source = app / "Pricing.cs"
    clean = "public static class Pricing { public static int Price(int n) => n * 100; }"
    source.write_text(clean)
    policy = app / "architecture.yaml"
    missing = check("check-failed", 2, "SPEC000")["diagnostics"][0]
    expect("ch-arch init" in missing["message"], missing)
    cli("init", "--template", "fcis")
    original = project.read_bytes(), policy.read_bytes()
    expect(f'Version="[{version}]"' in project.read_text(), project.read_text())
    cli("init", "--template", "fcis")
    expect(original == (project.read_bytes(), policy.read_bytes()), "Repeated init changed files")
    schema = json.loads(cli("schema"))
    expect(schema["properties"]["profile"]["enum"] == ["fcis-core", "solution"], schema)
    validated = json.loads(cli("validate", "--format", "json"))
    expect(validated["operation"] == "validate" and validated["status"] == "pass"
           and validated["project"] == project.name and validated["covered"] == [], validated)
    page = Page(cli("validate", "--format", "html"))
    expect(page.doc == validated and "Configuration only" in page.visible, page.doc)
    unsafe = 'ชื่อ</script><img src=x onerror=alert(1)>&".yaml'
    page = Page(cli("validate", "--policy", unsafe, "--format", "html", code=2))
    expect(page.doc["policy"] == unsafe and unsafe in page.visible, page.doc)
    expect("CLI001" in cli("baseline", "create", "--format", "html", code=2), "Unexpected baseline write")
    expect(not (app / "architecture.baseline.json").exists(), "Baseline was created")
    expect(not (app / "obj").exists() and not (app / "bin").exists(), "validate triggered a build")
    expect(original == (project.read_bytes(), policy.read_bytes()), "validate changed files")
    check("pass", 0)
    source.write_text(clean.replace("n * 100", "System.DateTime.UtcNow.Day"))
    blocked = check("block", 1, "FC012")
    issue = blocked["diagnostics"][0]
    guide = issue["guidance"]
    fixture = Path(__file__).with_name("clock-guidance.json")
    expected = json.loads(fixture.read_text(encoding="utf-8"))
    expect(guide == dict(expected, member="Pricing.Price(int)"), guide)
    text = cli("check", code=1)
    expect("block · " in text and "error FC012:" in text, text)
    page = Page(cli("check", "--format", "html", code=1))
    expect(page.doc == blocked and "Pricing.cs:1:" in page.visible, page.doc)
    expect(all(value in page.visible and value in text for value in guide.values()), guide)
    expect((issue["file"], issue["line"]) == ("Pricing.cs", 1), issue)
    sarif = json.loads(cli("check", "--format", "sarif", code=1))["runs"][0]
    expect(sarif["results"][0]["properties"]["guidance"] == guide, sarif)
    expect(sarif["results"][0]["ruleId"] == "FC012" and sarif["invocations"][0]["exitCode"] == 1, sarif)
    source.write_text(clean.replace("int n", "System.Func<int> f").replace("n * 100", "f()"))
    review = check("review", 3, "FC012U")
    expect(Page(cli("check", "--format", "html", code=3)).doc == review, review)
    source.write_text(clean)
    project.write_text(project.read_text().replace(f"[{version}]", "[0.0.1]"))
    check("check-failed", 2, "AR006")
    project.write_bytes(original[0])
    check("pass", 0)
    clock_guidance.exercise(source, cli, major)
    source.write_text(clean)
    unified(app, cli, project, policy, source, clean, major)
    print(f"SDK {sdk}, {version}: init twice, pass, block, SARIF, review, version mismatch, repair and unified policies passed")


def unified(app, cli, project, policy, source, clean, major):
    """Exercise the installed CLI against an imported Release-only reference."""
    custom = "ci/core rules.yaml"
    selected = app / custom
    selected.parent.mkdir()
    default = policy.read_text()
    coverage = ["FC012", "FC012U", "AR004"]
    rule = default + "dependencies:\n  allowProjects: "
    selected.write_text(rule + "[]\n")

    def report(status, code, *ids):
        data = json.loads(cli("check", "--policy", custom, "--format", "json", code=code))
        expect((data["status"], data["exit"], data["policy"]) == (status, code, custom), data)
        expect(data["covered"] == ([] if code == 2 else coverage), data)
        expect([d["id"] for d in data["diagnostics"]] == list(ids), data)
        return data

    # An observed empty inventory is valid. A missing policy or bad allowlist cannot fall back to default.
    validation = cli("validate", "--policy", custom)
    expect(custom in validation and "configuration only" in validation, validation)
    report("pass", 0)
    target = "Contracts/Contracts.csproj"
    contracts = app / target
    contracts.parent.mkdir()
    library = f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework></PropertyGroup></Project>'
    # Core never names Shared. The SDK adds it to Core's ProjectReference items during the build.
    (app / "Shared").mkdir()
    (app / "Shared/Shared.csproj").write_text(library)
    contracts.write_text(library.replace(
        "</Project>", '<ItemGroup><ProjectReference Include="../Shared/Shared.csproj" /></ItemGroup></Project>'))
    (app / "Directory.Build.targets").write_text(
        """<Project><ItemGroup Condition="'$(MSBuildProjectName)' == 'Shop.Core' and '$(Configuration)' == 'Release'">
        <Compile Remove="Contracts/**/*.cs;Shared/**/*.cs" />
        <ProjectReference Include="Contracts/./Contracts.csproj" />
        </ItemGroup></Project>""")
    issue = report("block", 1, "AR004")["diagnostics"][0]
    expect(issue["file"] == project.name and target in issue["message"], issue)
    source.write_text(clean.replace("int n", "System.Func<int> f").replace("n * 100", "f()"))
    report("block", 1, "FC012U", "AR004")
    sarif = json.loads(cli("check", "--format", "sarif", "--policy", custom, code=1))["runs"][0]
    expect([r["ruleId"] for r in sarif["results"]] == ["FC012U", "AR004"], sarif)
    expect(sarif["properties"]["policy"] == custom and sarif["properties"]["covered"] == coverage, sarif)
    expect(sarif["invocations"][0]["exitCode"] == 1, sarif)
    source.write_text(clean.replace("n * 100", "System.DateTime.UtcNow.Day"))
    report("block", 1, "FC012", "AR004")
    source.write_text("public class Broken {")
    report("check-failed", 2, "AR006")
    source.write_text(clean.replace("int n", "System.Func<int> f").replace("n * 100", "f()"))
    selected.write_text(rule + f"[{target}]\n")
    report("review", 3, "FC012U")
    source.write_text(clean)
    text = cli("check", "--policy", custom)
    expect(custom in text and "pass · " in text, text)
    # Init configures only the default policy's project. The message for another one must be enough.
    selected.write_text(default.replace(project.name, target) + "dependencies:\n  allowProjects: [Shared/Shared.csproj]\n")
    message = report("check-failed", 2, "AR006")["diagnostics"][0]["message"]
    reference = re.search("<PackageReference .*?/>", message)
    expect(reference and target in message, message)
    contracts.write_text(contracts.read_text().replace("</ItemGroup>", reference[0] + "</ItemGroup>"))
    report("pass", 0)
    selected.write_text(rule + f"[{target}, {target}]\n")
    error = report("check-failed", 2, "SPEC006")["diagnostics"][0]
    invalid = json.loads(cli("validate", "--format", "json", "--policy", custom, code=2))
    expect(invalid["diagnostics"] == [error] and invalid["covered"] == [], invalid)
    failure = json.loads(cli("validate", "--policy", custom, "--format", "sarif", code=2))["runs"][0]
    expect(failure["properties"]["operation"] == "validate" and failure["invocations"][0]["exitCode"] == 2, failure)
    location = failure["results"][0]["locations"][0]["physicalLocation"]
    expect(location["artifactLocation"]["uri"] == "ci/core%20rules.yaml"
           and location["region"]["startLine"] == error["line"], location)
    expect(error["file"] == custom and error["line"] > 0, error)
    selected.write_text(rule + "[../Contracts.csproj]\n")
    report("check-failed", 2, "SPEC004")
    selected.unlink()
    report("check-failed", 2, "SPEC000")
    missing = json.loads(cli("validate", "--policy", custom, "--format", "json", code=2))
    expect(missing["diagnostics"][0]["id"] == "SPEC000" and missing["policy"] == custom, missing)
    selected.symlink_to(policy)
    report("check-failed", 2, "CLI002")
    for args in (("--policy", "../architecture.yaml"), ("--policy", custom, "--policy", policy.name),
                 ("--format", "text"), ("--policy",)):
        bad = json.loads(cli("check", "--format", "json", *args, code=2))
        expect(bad["status"] == "check-failed" and bad["covered"] == [], bad)
    for args in (("--policy", "--format", "json"),
                 ("--policy", custom, "--policy", policy.name, "--format", "json")):
        bad = json.loads(cli("check", *args, code=2))
        expect([d["id"] for d in bad["diagnostics"]] == ["CLI001"], bad)
    expect(policy.read_text() == default, "check modified the default policy")
    legacy = json.loads(cli("check", "--format", "json"))
    expect(legacy["covered"] == coverage[:2] and "policy" not in legacy and not legacy["diagnostics"], legacy)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch consumer ") as directory:
        exercise(Path(directory), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
