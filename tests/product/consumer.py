"""Install both packages in a fresh consumer outside the framework checkout."""
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET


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
    cli("init", "--template", "fcis")
    original = project.read_bytes(), policy.read_bytes()
    expect(f'Version="[{version}]"' in project.read_text(), project.read_text())
    cli("init", "--template", "fcis")
    expect(original == (project.read_bytes(), policy.read_bytes()), "Repeated init changed files")
    check("pass", 0)
    source.write_text(clean.replace("n * 100", "System.DateTime.UtcNow.Day"))
    issue = check("block", 1, "FC012")["diagnostics"][0]
    expect((issue["file"], issue["line"]) == ("Pricing.cs", 1), issue)
    sarif = json.loads(cli("check", "--format", "sarif", code=1))["runs"][0]
    expect(sarif["results"][0]["ruleId"] == "FC012" and sarif["invocations"][0]["exitCode"] == 1, sarif)
    source.write_text(clean.replace("int n", "System.Func<int> f").replace("n * 100", "f()"))
    check("review", 3, "FC012U")
    source.write_text(clean)
    project.write_text(project.read_text().replace(f"[{version}]", "[0.0.1]"))
    check("check-failed", 2, "AR006")
    project.write_bytes(original[0])
    check("pass", 0)
    print(f"SDK {sdk}, {version}: init twice, pass, block, SARIF, review, version mismatch and repair passed")


if __name__ == "__main__":
    with TemporaryDirectory(prefix="ch consumer ") as directory:
        exercise(Path(directory), Path(sys.argv[1]).resolve(), int(sys.argv[2]))
