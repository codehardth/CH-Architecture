"""Exercise only installed packages in clean git clones outside this checkout."""

import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import perf_counter
from urllib.parse import unquote
from xml.etree import ElementTree
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
WORK = HERE / ".work"
BASE = ElementTree.parse(HERE / "Directory.Build.props").findtext(".//Version")


def package_version(project, *options):
    query = ["dotnet", "msbuild", project, "-getProperty:Version", *options]
    return subprocess.check_output(query, cwd=HERE, text=True).strip()


# CI adds its run number. The recorded evidence keeps the base version.
VERSION = package_version("Cli")
CORE = "src/Shop Core/Shop.Core.csproj"
PRICE = "src/Shop Core/Price rule.cs"
CLEAN = "public static class Pricing\n{\n    public static int Cents(int count) => count * 100;\n}\n"
CLOCK = CLEAN.replace("count * 100", "System.DateTime.UtcNow.Day")
CALLBACK = CLEAN.replace("int count", "System.Func<int> f").replace(
    "count * 100", "f()"
)
REGEX = """using System.Text.RegularExpressions;
public static partial class Sku
{
    [GeneratedRegex("^[A-Z]+[0-9]+$")] public static partial Regex Format();
}
"""
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
INIT = ["ch-arch", "init", "--template", "fcis"]
CHECK = ["ch-arch", "check", "--format", "json"]
INSTALL = [
    "dotnet",
    "tool",
    "install",
    "CH.Architecture",
    "--version",
    VERSION,
    "--tool-path",
    "../tools",
]


def require(ok, detail):
    if not ok:
        raise RuntimeError(detail)


def invoke(args, cwd, env=None, exit=0):
    process = subprocess.run(
        args, cwd=cwd, env=env, capture_output=True, text=True, timeout=300
    )
    require(
        process.returncode == exit,
        (args, process.returncode, process.stdout[-1800:], process.stderr[-600:]),
    )
    return process.stdout


def pack():
    for project in ["Analyzer", "Cli"]:
        require(package_version(project) == VERSION, "package versions differ")
        require(
            package_version(project, "-p:ChArchBuild=42") == BASE + ".42",
            "build number missing from version",
        )
    for project in ["Analyzer", "Cli"]:
        invoke(["dotnet", "restore", project, "--locked-mode"], HERE)
        invoke(["dotnet", "pack", project, "-c", "Release", "--no-restore"], HERE)
    for name, asset in [
        ("CH.Architecture", "tools/net11.0/any/CH.Architecture.dll"),
        ("CH.Architecture.Purity", "analyzers/dotnet/cs/CH.Architecture.Purity.dll"),
    ]:
        package = WORK / "feed" / f"{name}.{VERSION}.nupkg"
        with ZipFile(package) as z:
            require(asset in z.namelist(), z.namelist())
            if name.endswith("Purity"):
                require(
                    "build/CH.Architecture.Purity.targets" in z.namelist(), z.namelist()
                )
                require(
                    not any(p.startswith("lib/") for p in z.namelist()), z.namelist()
                )
    print("Packed CLI and analyzer", VERSION, flush=True)


def fixture(root):
    src = root / "origin"
    (src / CORE).parent.mkdir(parents=True)
    (src / CORE).write_bytes(
        b'\xef\xbb\xbf<Project Sdk="Microsoft.NET.Sdk">\r\n  <!-- keep this comment -->\r\n  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>\r\n</Project>\r\n'
    )
    shutil.copyfile(HERE / "global.json", src / "global.json")
    (src / PRICE).write_text(CLEAN)
    (src / "Shell").mkdir()
    (src / "Shell/Shell.csproj").write_text(
        f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="../{CORE}"/></ItemGroup></Project>'
    )
    (src / "Shell/Clock.cs").write_text(
        "public class Clock { public int Day => System.DateTime.UtcNow.Day; }"
    )
    (src / ".gitignore").write_text("bin/\nobj/\n")
    (src / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/><add key="ch" value="../feed"/></packageSources></configuration>'
    )
    invoke(["git", "init", "-q"], src)
    invoke(["git", "add", "."], src)
    invoke(
        [
            "git",
            "-c",
            "user.name=Fixture",
            "-c",
            "user.email=fixture@example.invalid",
            "commit",
            "-qm",
            "Existing app",
        ],
        src,
    )
    return src


def environment(root):
    home = str(root / "home")
    return dict(
        os.environ,
        HOME=home,
        DOTNET_CLI_HOME=home,
        NUGET_PACKAGES=str(root / "packages"),
        NUGET_HTTP_CACHE_PATH=str(root / "http"),
        XDG_CONFIG_HOME=str(root / "config"),
        DOTNET_CLI_TELEMETRY_OPTOUT="1",
        DOTNET_NOLOGO="1",
        DOTNET_CLI_UI_LANGUAGE="en-US",
        PATH=str(root / "tools") + os.pathsep + os.environ["PATH"],
    )


def scan(repo, env, verdict, code=None):
    report = json.loads(invoke(CHECK, repo, env, CODES[verdict]))
    require(
        report["schema"] == "ch.architecture/1"
        and report["status"] == verdict
        and report["exit"] == CODES[verdict],
        report,
    )
    expected = [] if verdict == "check-failed" else ["FC012", "FC012U"]
    require(report["covered"] == expected, report)
    require(
        [d["id"] for d in report["diagnostics"]] == ([code] if code else []), report
    )
    return report


def trial(root, env, label):
    repo = root / label
    invoke(["git", "clone", "--no-local", "origin", label], root, env)
    require(not invoke(["git", "status", "--porcelain"], repo, env), "dirty fixture")
    project, price, policy = (repo / CORE, repo / PRICE, repo / "architecture.yaml")
    original = project.read_bytes()
    require(not (root / "tools").exists(), "tool already installed")
    if label == "cold":
        require(not (root / "packages").exists(), "package cache already exists")
    start = perf_counter()
    invoke(INSTALL, repo, env)
    require(
        invoke(["ch-arch", "--version"], repo, env).strip() == VERSION,
        "wrong CLI version",
    )
    invoke(INIT, repo, env)
    current = (project.read_bytes(), policy.read_bytes())
    require(
        current[0].startswith(original.split(b"</Project>")[0])
        and current[0].count(b"CH.Architecture.Purity") == 1,
        "project changed",
    )
    invoke(INIT, repo, env)
    require(
        current == (project.read_bytes(), policy.read_bytes()),
        "init changed files on repeat",
    )
    scan(repo, env, "pass")
    price.write_text(CLOCK)
    block = scan(repo, env, "block", "FC012")
    d = block["diagnostics"][0]
    require(
        (d["file"], d["line"], d["column"])
        == (PRICE, 3, CLOCK.splitlines()[2].index("System.") + 1),
        d,
    )
    price.write_text(CLEAN)
    scan(repo, env, "pass")
    elapsed = round(perf_counter() - start, 3)
    print(f"{label}: {elapsed} seconds, pass -> FC012 -> pass", flush=True)
    require(elapsed <= 300, "five-minute budget exceeded")
    return elapsed, block


def regressions(repo, env, block):
    policy, project, price = repo / "architecture.yaml", repo / CORE, repo / PRICE
    initial, xml = policy.read_text(), project.read_bytes()
    passed = []

    def probe(name, expected, rule):
        report = scan(repo, env, expected, rule)
        passed.append(name)
        return report

    # A clean Shell uses the clock and references Core. The analyzer must stay private.
    invoke(
        [
            "dotnet",
            "build",
            "Shell",
            "-c",
            "Release",
            "--no-incremental",
            "-p:UseSharedCompilation=false",
        ],
        repo,
        env,
    )
    passed.append("shell-not-analyzed")
    price.write_text(CLOCK)
    require(
        "FC012"
        in invoke(
            ["dotnet", "build", CORE, "-c", "Release", "-p:UseSharedCompilation=false"],
            repo,
            env,
            1,
        ),
        "build did not block",
    )
    passed.append("native-build")
    text = invoke(["ch-arch", "check"], repo, env, 1)
    require(PRICE + "(3," in text and "FC012" in text, text)
    passed.append("text")

    def sarif(exit):
        doc = json.loads(
            invoke(["ch-arch", "check", "--format", "sarif"], repo, env, exit)
        )
        run = doc["runs"][0]
        require(
            doc["version"] == "2.1.0"
            and run["invocations"]
            == [{"executionSuccessful": exit != 2, "exitCode": exit}],
            doc,
        )
        return run["results"][0]

    result = sarif(1)
    loc = result["locations"][0]["physicalLocation"]
    require(
        result["ruleId"] == "FC012"
        and unquote(loc["artifactLocation"]["uri"]) == PRICE
        and loc["region"]
        == {"startLine": 3, "startColumn": block["diagnostics"][0]["column"]},
        result,
    )
    passed.append("sarif")
    price.write_text(CALLBACK)
    probe("unresolved-review", "review", "FC012U")
    policy.write_text(initial.replace("review", "block"))
    invoke(INIT, repo, env)
    require(
        policy.read_text() == initial.replace("review", "block"),
        "custom policy overwritten",
    )
    probe("unresolved-block", "block", "FC012U")
    policy.write_text(initial)
    price.write_text("#pragma warning disable FC012\n" + CLOCK)
    hidden = probe("pragma", "check-failed", "AR006")["diagnostics"][0]
    require(
        (hidden["file"], hidden["line"]) == (PRICE, 4)
        and hidden["message"].startswith("Suppressed FC012, 1 in this file."),
        hidden,
    )
    # The .NET regex generator disables every warning in the file it writes.
    price.write_text(REGEX)
    hidden = json.loads(invoke(CHECK, repo, env, 2))["diagnostics"]
    require(
        hidden
        and all(
            d["id"] == "AR006"
            and d["file"].endswith("/RegexGenerator.g.cs")
            and d["line"] > 0
            and d["message"].startswith("Suppressed FC012")
            for d in hidden
        ),
        hidden,
    )
    passed.append("generated-suppression")
    price.write_text(CLEAN)
    for tag, name in [
        ("<NoWarn>FC012</NoWarn>", "no-warn"),
        ("<RunAnalyzers>false</RunAnalyzers>", "disabled-analyzer"),
    ]:
        prop = repo / "Directory.Build.props"
        prop.write_text(f"<Project><PropertyGroup>{tag}</PropertyGroup></Project>")
        probe(name, "check-failed", "AR006")
        prop.unlink()
    price.write_text(CLOCK)
    config = repo / ".editorconfig"
    config.write_text("root = true\n[*.cs]\ndotnet_diagnostic.FC012.severity = none\n")
    probe("editorconfig", "check-failed", "AR006")
    config.unlink()
    price.write_text("class Broken { not csharp }")
    probe("compiler-error", "check-failed", "AR006")
    price.write_text(CLEAN)
    project.write_bytes(
        xml.replace(
            b"</Project>",
            b"""<Target Name="Drop" BeforeTargets="CoreCompile"><ItemGroup>
        <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'CH.Architecture.Purity'" />
        </ItemGroup></Target></Project>""",
        )
    )
    probe("removed-analyzer", "check-failed", "AR006")
    project.write_bytes(xml.split(b"  <ItemGroup>")[0] + b"</Project>\r\n")
    probe("removed-package", "check-failed", "AR006")
    project.write_bytes(xml)
    for name, data, code in [
        ("unknown", initial + "skip: true\n", "SPEC003"),
        ("traversal", initial.replace(CORE, "../" + CORE), "CLI002"),
        ("duplicate", initial + "version: 1\n", "SPEC002"),
    ]:
        policy.write_text(data)
        probe(name, "check-failed", code)
        invoke(INIT, repo, env, 2)
        require(
            policy.read_text() == data and project.read_bytes() == xml,
            "overwrote conflict",
        )
    require(sarif(2)["ruleId"] == "SPEC002", "invalid policy SARIF")
    passed.append("invalid-sarif")
    policy.unlink()
    probe("no-policy", "check-failed", "SPEC000")
    (repo / "Other.Core.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk" />')
    invoke(INIT, repo, env, 2)
    require(not policy.exists() and project.read_bytes() == xml, "ambiguous init")
    passed.append("ambiguous-init")
    central = repo / "Directory.Packages.props"
    central.write_text("<Project />")
    invoke(INIT + ["--project", CORE], repo, env, 2)
    require(
        not policy.exists() and project.read_bytes() == xml,
        "central package policy modified",
    )
    central.unlink()
    passed.append("central-management")
    for name, edited in [
        ("version-conflict", xml.replace(VERSION.encode(), b"0.0.1")),
        ("multi-target", xml.replace(b"TargetFramework", b"TargetFrameworks")),
    ]:
        project.write_bytes(edited)
        output = invoke(INIT + ["--project", CORE], repo, env, 2)
        require(name != "version-conflict" or f"[{VERSION}]" in output, output)
        require(
            not policy.exists() and project.read_bytes() == edited,
            "modified incompatible project",
        )
        passed.append(name)
    project.write_bytes(xml)
    invoke(INIT + ["--project", CORE], repo, env)
    probe("explicit-project", "pass", None)
    invoke(["ch-arch", "check", "--format", "bogus"], repo, env, 2)
    passed.append("usage")
    passed.append("build-version")
    return passed


def main():
    pack()
    with TemporaryDirectory(prefix="external app ") as tmp:
        root = Path(tmp)
        shutil.copytree(WORK / "feed", root / "feed")
        fixture(root)
        env = environment(root)
        cold, block = trial(root, env, "cold")
        shutil.rmtree(root / "tools")
        warm, repeat = trial(root, env, "warm")
        require(block == repeat, "unstable report")
        print("Verifying failures and diagnostics", flush=True)
        checks = regressions(root / "warm", env, block)
    print(len(checks), "regressions passed", flush=True)
    report = dict(
        package=VERSION,
        sdk=invoke(["dotnet", "--version"], HERE).strip(),
        platform=platform.system() + " " + platform.machine(),
        feed="local folder",
        budgetSeconds=300,
        seconds=dict(cold=cold, warm=warm),
        install=INSTALL,
        init=INIT,
        check=CHECK,
        sequence=["pass", block, "pass"],
        regressions=checks,
    )
    snapshot = json.dumps(report, indent=2, sort_keys=True) + "\n"
    (WORK / "timings.json").write_text(snapshot)
    snapshot = snapshot.replace(VERSION, BASE)
    report = json.loads(snapshot)
    if sys.argv[1:] == ["--record"]:
        (HERE / "results/evidence.json").write_text(snapshot)
    else:
        previous = json.loads((HERE / "results/evidence.json").read_text())
        for key in ["seconds", "platform"]:
            previous.pop(key)
            report.pop(key)
        require(previous == report, "Unexpected change to installation evidence")


if __name__ == "__main__":
    main()
