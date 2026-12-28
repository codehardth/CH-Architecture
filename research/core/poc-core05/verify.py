"""Exercise only installed packages in clean git clones outside this checkout."""

import argparse
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
from tempfile import TemporaryDirectory
from time import perf_counter
from urllib.parse import unquote
from xml.etree import ElementTree
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
WORK = HERE / ".work"
BASE = ElementTree.parse(HERE / "Directory.Build.props").findtext(".//Version")


# Run in each project's directory. Analyzer/global.json selects the .NET 10 SDK, the CLI needs C# 15.
def package_version(project, *options):
    query = ["dotnet", "msbuild", "-getProperty:Version", *options]
    return subprocess.check_output(query, cwd=HERE / project, text=True).strip()


# CI adds its run number. The recorded evidence keeps the base version.
VERSION = package_version("Cli")
FEED = WORK / "feed"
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
JSON_CONTEXT = """using System.Text.Json.Serialization;
public record Item(int Id);
[JsonSerializable(typeof(Item))] public partial class ItemContext : JsonSerializerContext;
"""
ENTITY = """public class Item
{
    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    private Item() { }
    public Item(int id) { this.Id = id; }
    public static Item Create(int id, string name) => new() { Id = id, Name = name };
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


def use(feed):
    """Test packages built elsewhere instead of packing this directory."""
    global FEED, VERSION
    (cli,) = [p for p in feed.glob("CH.Architecture.*.nupkg") if ".Purity." not in p.name]
    INSTALL[INSTALL.index(VERSION)] = version = cli.stem.removeprefix("CH.Architecture.")
    FEED, VERSION = feed.resolve(), version


def pack():
    for project in ["Analyzer", "Cli"]:
        require(package_version(project) == VERSION, "package versions differ")
        require(
            package_version(project, "-p:ChArchBuild=42") == BASE + ".42",
            "build number missing from version",
        )
    for project in ["Analyzer", "Cli"]:
        invoke(["dotnet", "restore", "--locked-mode"], HERE / project)
        invoke(["dotnet", "pack", "-c", "Release", "--no-restore"], HERE / project)
    for name, asset in [
        ("CH.Architecture", "tools/net10.0/any/CH.Architecture.dll"),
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


def generated(repo, env, probe, passed):
    """Findings in generator output are summarized and wait for a named decision."""
    policy, project, price = repo / "architecture.yaml", repo / CORE, repo / PRICE
    initial, xml = policy.read_text(), project.read_bytes()
    regex = "System.Text.RegularExpressions.Generator"

    def summary(report, name, accepted):
        (row,) = report["generated"]
        require(
            (row["generator"], row["accepted"]) == (name, accepted)
            and row["findings"] >= row["forbidden"] > 0,
            row,
        )

    # The .NET regex generator also disables every warning in the file it writes.
    price.write_text(REGEX)
    build = ["dotnet", "build", CORE, "-c", "Release", "-p:UseSharedCompilation=false"]
    invoke(build, repo, env)
    passed.append("generated-native-build")
    report = probe("generated-review", "review", "FC012G")
    summary(report, regex, False)
    (finding,) = report["diagnostics"]
    require(
        finding["file"].endswith("/RegexGenerator.g.cs")
        and finding["line"] > 0
        and finding["message"].startswith(regex + " generated code with "),
        finding,
    )
    policy.write_text(initial.replace("review", "block"))
    probe("generated-strict", "block", "FC012G")
    accept = initial + f"acceptedGenerators: [{regex}]\n"
    policy.write_text(accept)
    summary(probe("generated-accepted", "pass", None), regex, True)
    price.write_text(REGEX + CLOCK)
    probe("generated-accepted-clock", "block", "FC012")
    price.write_text(JSON_CONTEXT)
    summary(
        probe("generator-not-accepted", "review", "FC012G"),
        "System.Text.Json.SourceGeneration",
        False,
    )
    # A header is only text. It does not make hand-written code generated.
    price.write_text("// <auto-generated/>\n" + CLOCK)
    probe("generated-header", "block", "FC012")
    price.write_text(CLEAN)
    # Neither is a file placed where the compiler would put generator output.
    fake = project.parent / "obj/Release/net11.0/Fake/Fake.Generator/Clock.g.cs"
    fake.parent.mkdir(parents=True)
    fake.write_text(CLOCK.replace("Pricing", "Hidden"))
    policy.write_text(initial + "acceptedGenerators: [Fake]\n")
    include = f'<ItemGroup><Compile Include="{fake}" /></ItemGroup>'
    late = f'<Target Name="Late" BeforeTargets="CoreCompile">{include}</Target>'
    for name, body in [("generated-lookalike", include), ("late-lookalike", late)]:
        project.write_bytes(xml.replace(b"</Project>", body.encode() + b"</Project>"))
        probe(name, "check-failed", "AR006")
    # SARIF reports the mapped location. Eligibility must use the physical tree instead.
    mapped = fake.with_name("Original.cs")
    mapped.write_text("// existing line mapping input")
    for name, body, directive in [
        ("mapped-compile", include, f'#line 700 "{mapped}"'),
        ("mapped-late-compile", late, f'#line 23 "{mapped}"'),
        ("mapped-hidden-compile", include, "#line hidden"),
    ]:
        project.write_bytes(xml.replace(b"</Project>", body.encode() + b"</Project>"))
        fake.write_text(directive + "\n" + CLOCK.replace("Pricing", "Hidden"))
        failure = probe(name, "check-failed", "AR006")
        (finding,) = failure["diagnostics"]
        require(finding.get("file") == fake.relative_to(repo).as_posix()
                and finding.get("line") == 4 and not failure.get("generated"), failure)
    project.write_bytes(xml)
    shutil.rmtree(fake.parents[1])
    price.write_text(JSON_CONTEXT)
    policy.write_text(accept.replace(regex, "System.Text.Json.SourceGeneration"))
    probe("json-accepted", "pass", None)
    # Acceptance is for findings on record. A setting that removes them hides future ones too.
    for name, file, text in [
        (
            "generated-severity-none",
            ".editorconfig",
            "root = true\n[*.cs]\ndotnet_diagnostic.FC012G.severity = none\n",
        ),
        (
            "generated-no-warn",
            "Directory.Build.props",
            "<Project><PropertyGroup><NoWarn>FC012G</NoWarn></PropertyGroup></Project>",
        ),
    ]:
        (repo / file).write_text(text)
        probe(name, "check-failed", "AR006")
        (repo / file).unlink()
    policy.write_text(initial + "acceptedGenerators: [Vogen, Vogen]\n")
    probe("duplicate-generator", "check-failed", "SPEC006")
    policy.write_text(initial)
    price.write_text(CLEAN)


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
    price.write_text(ENTITY)
    probe("entity-factory", "pass", None)
    price.write_text(ENTITY.replace("private Item() { }", "public void Rename(string name) => Name = name;\n    private Item() { }"))
    probe("entity-mutation", "block", "FC012")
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
    price.write_text(CLEAN)
    generated(repo, env, probe, passed)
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
    # NuGet rejects the pinned Version already in this project once versions are managed centrally.
    central.write_text(
        "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>"
    )
    invoke(INIT + ["--project", CORE], repo, env, 2)
    require(
        not policy.exists() and project.read_bytes() == xml,
        "project modified under central package management",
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
    return passed


def main():
    parser = argparse.ArgumentParser()
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--feed", type=Path, help="Use packages built elsewhere")
    source.add_argument("--record", action="store_true")
    args = parser.parse_args()
    if args.feed:
        use(args.feed)
    else:
        pack()
    with TemporaryDirectory(prefix="external app ") as tmp:
        root = Path(tmp)
        shutil.copytree(FEED, root / "feed")
        fixture(root)
        env = environment(root)
        cold, block = trial(root, env, "cold")
        shutil.rmtree(root / "tools")
        warm, repeat = trial(root, env, "warm")
        require(block == repeat, "unstable report")
        print("Verifying failures and diagnostics", flush=True)
        checks = regressions(root / "warm", env, block)
    # Only pack() checks how the version is built, so a supplied feed cannot claim it.
    if not args.feed:
        checks.append("build-version")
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
    if not args.feed:
        (WORK / "timings.json").write_text(snapshot)
    snapshot = snapshot.replace(VERSION, BASE)
    report = json.loads(snapshot)
    if args.record:
        (HERE / "results/evidence.json").write_text(snapshot)
    else:
        previous = json.loads((HERE / "results/evidence.json").read_text())
        for key in ["seconds", "platform"]:
            previous.pop(key)
            report.pop(key)
        if args.feed:
            previous["regressions"].remove("build-version")
            # External feeds can contain the original CLI or the product CLI.
            # The product consumer test also requires this extension to be present.
            if "guidance" in block["diagnostics"][0]:
                expected = HERE.parents[2] / "tests/product/clock-guidance.json"
                previous["sequence"][1]["diagnostics"][0]["guidance"] = json.loads(
                    expected.read_text(encoding="utf-8")
                )
        require(previous == report, "Unexpected change to installation evidence")


if __name__ == "__main__":
    main()
