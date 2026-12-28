"""Install both packages in a repository with central package management and only a .NET 10 SDK."""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
SNAPSHOT = HERE / "results/evidence.json"
PACKAGE = "CH.Architecture.Purity"
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
DOMAIN = "Shop.Domain/Shop.Domain.csproj"
CLEAN = "namespace Shop;\npublic static class Pricing { public static int Cents(int count) => count * 100; }\n"
CLOCK = CLEAN.replace("count * 100", "System.DateTime.UtcNow.Day")
MANAGED = "<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>"


def require(ok, detail):
    if not ok:
        raise RuntimeError(detail)


def props(*values, items=""):
    return f"<Project>\n  <PropertyGroup>{''.join(values)}</PropertyGroup>\n{items}</Project>\n"


def sources(*feeds):
    rows = "".join(f'<add key="{key}" value="{path}"/>' for key, path in feeds)
    return f"<configuration><packageSources><clear/>{rows}</packageSources></configuration>\n"


class Repository:
    """One existing application. Shared files decide the target framework and package versions."""

    def __init__(self, root, name, feed, tools, cache):
        self.path = root / name
        self.feed = feed
        self.env = dict(
            os.environ,
            HOME=str(root / "home"),
            DOTNET_CLI_HOME=str(root / "home"),
            NUGET_PACKAGES=str(root / cache),
            NUGET_HTTP_CACHE_PATH=str(root / "http"),
            XDG_CONFIG_HOME=str(root / "config"),
            DOTNET_CLI_TELEMETRY_OPTOUT="1",
            DOTNET_NOLOGO="1",
            DOTNET_CLI_UI_LANGUAGE="en-US",
            PATH=str(tools) + os.pathsep + os.environ["PATH"],
        )
        self.write("global.json", '{ "sdk": { "version": "10.0.100", "rollForward": "latestPatch" } }\n')
        self.write(
            "Directory.Build.props",
            props(
                "<TargetFramework>net10.0</TargetFramework>",
                "<Nullable>enable</Nullable>",
                "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>",
            ),
        )
        self.write("Directory.Packages.props", props(MANAGED))
        self.write("NuGet.Config", sources(("ch", feed)))
        self.write(DOMAIN, '<Project Sdk="Microsoft.NET.Sdk">\n</Project>\n')
        self.write("Shop.Domain/Pricing.cs", CLEAN)
        self.write(
            "Shop.Infrastructure/Shop.Infrastructure.csproj",
            '<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup><ProjectReference Include="../'
            + DOMAIN
            + '" /></ItemGroup>\n</Project>\n',
        )
        self.write(
            "Shop.Infrastructure/Clock.cs",
            "namespace Shop;\npublic static class Clock { public static int Day => System.DateTime.UtcNow.Day; }\n",
        )
        self.write(".gitignore", "bin/\nobj/\n")
        self.run(["git", "init", "-q"])
        self.run(["git", "add", "."])
        self.run(
            ["git", "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid"]
            + ["commit", "-qm", "Existing app"]
        )

    def write(self, name, text):
        file = self.path / name
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(text)

    def read(self, name):
        return (self.path / name).read_text()

    def run(self, args, exit=0):
        process = subprocess.run(
            args, cwd=self.path, env=self.env, capture_output=True, text=True, timeout=300
        )
        require(
            process.returncode == exit,
            (args, process.returncode, process.stdout[-1500:], process.stderr[-600:]),
        )
        return process.stdout

    def init(self, exit=0):
        return self.run(["ch-arch", "init", "--template", "fcis", "--project", DOMAIN], exit)

    def changed(self):
        return sorted(line[3:] for line in self.run(["git", "status", "--porcelain"]).splitlines())

    def check(self, verdict, code=None):
        report = json.loads(self.run(["ch-arch", "check", "--format", "json"], CODES[verdict]))
        require(
            report["status"] == verdict
            and [d["id"] for d in report["diagnostics"]] == ([code] if code else []),
            report,
        )
        return report["diagnostics"][0] if code else None

    def reference(self):
        (line,) = [x.strip() for x in self.read(DOMAIN).splitlines() if PACKAGE in x]
        return line


def alternate_version(feed, version):
    # Only the disposable feed changes. A usable analyzer with identical rules ensures
    # that neither a failed restore nor missing FC012 coverage can mask version drift.
    other = version + ".99"
    with ZipFile(feed / f"{PACKAGE}.{version}.nupkg") as src, ZipFile(feed / f"{PACKAGE}.{other}.nupkg", "w") as dst:
        for item in src.infolist():
            data = src.read(item)
            if item.filename.endswith(".nuspec"):
                old = f"<version>{version}</version>".encode()
                require(data.count(old) == 1, item.filename)
                data = data.replace(old, f"<version>{other}</version>".encode())
            dst.writestr(item, data)
    return other


def cases(new, version, feed, root):
    pin = f'"[{version}]"'
    entry = f'  <ItemGroup><PackageVersion Include="{PACKAGE}" Version={pin} /></ItemGroup>\n'
    passed = {}

    # The usual case. Shared files stay as the team wrote them.
    repo = new("override")
    sdk = repo.run(["dotnet", "--version"]).strip()
    require(sdk.startswith("10.0."), sdk)
    repo.init()
    require(repo.changed() == [DOMAIN, "architecture.yaml"], repo.changed())
    require(
        repo.reference() == f'<PackageReference Include="{PACKAGE}" VersionOverride={pin} PrivateAssets="all" />',
        repo.reference(),
    )
    before = repo.read(DOMAIN)
    repo.init()
    require(repo.read(DOMAIN) == before, "init is not repeatable")
    repo.check("pass")
    repo.write("Shop.Domain/Pricing.cs", CLOCK)
    finding = repo.check("block", "FC012")
    require((finding["file"], finding["line"]) == ("Shop.Domain/Pricing.cs", 2), finding)
    build = ["dotnet", "build", "-c", "Release", "-p:UseSharedCompilation=false"]
    require("error FC012" in repo.run([*build, DOMAIN], 1), "native build did not block")
    repo.write("Shop.Domain/Pricing.cs", CLEAN)
    repo.check("pass")
    repo.run([*build, "Shop.Infrastructure"])
    passed["version-override"] = ["pass", "block FC012", "pass"]

    # A team may prefer its own entry. The project then needs no version.
    repo = new("central")
    repo.write("Directory.Packages.props", props(MANAGED, items=entry))
    shared = repo.read("Directory.Packages.props")
    repo.init()
    require(
        repo.reference() == f'<PackageReference Include="{PACKAGE}" PrivateAssets="all" />'
        and repo.read("Directory.Packages.props") == shared,
        repo.reference(),
    )
    repo.check("pass")
    repo.write("Directory.Packages.props", shared.replace(version, "0.0.1"))
    require(version in repo.check("check-failed", "AR006")["message"], "version drift accepted")
    passed["central-entry"] = ["pass", "check-failed AR006 on version drift"]

    def refused(name, file, text, expected):
        repo = new(name)
        repo.write(file, text)
        original = repo.read(DOMAIN)
        output = repo.init(2)
        require(expected in output, output)
        require(
            repo.read(DOMAIN) == original and not (repo.path / "architecture.yaml").exists(),
            "changed files after refusing",
        )
        passed[name] = "init refused, files unchanged"
        return repo

    refused("other-central-version", "Directory.Packages.props",
            props(MANAGED, items=entry.replace(version, "0.0.1")), "its entry in Directory.Packages.props")
    refused("multi-target", "Directory.Build.props",
            props("<TargetFrameworks>net10.0;net9.0</TargetFrameworks>"), "single-target")
    locked = props(MANAGED, "<CentralPackageVersionOverrideEnabled>false</CentralPackageVersionOverrideEnabled>")
    repo = refused("override-disabled", "Directory.Packages.props", locked, "<PackageVersion Include=")
    # Following that message must be enough.
    repo.write("Directory.Packages.props", locked.replace("</Project>", entry + "</Project>"))
    repo.init()
    repo.check("pass")
    passed["override-disabled"] = "init refused with the entry to add, then pass"

    # The file alone does not switch central management on.
    repo = new("inactive")
    repo.write("Directory.Packages.props", "<Project />\n")
    repo.init()
    require(f"Version={pin}" in repo.reference(), repo.reference())
    repo.check("pass")
    passed["inactive-file"] = "pass with Version"

    release = '''Condition="'$(Configuration)' == 'Release'"'''
    repo = new("release-only")
    repo.write("Directory.Packages.props", props(MANAGED.replace(">", f" {release}>", 1)))
    repo.init()
    require(f"VersionOverride={pin}" in repo.reference(), repo.reference())
    repo.check("pass")
    passed["release-only"] = "pass with VersionOverride"
    refused("release-multi", "Directory.Build.props",
            props(f"<TargetFrameworks {release}>net10.0;net9.0</TargetFrameworks>"), "single-target")

    repo = new("project-opt-out")
    repo.write("Directory.Packages.props", props(MANAGED, items=entry.replace(version, "0.0.1")))
    opt_out = MANAGED.replace("true", "false")
    repo.write(DOMAIN, repo.read(DOMAIN).replace("</Project>", f"<PropertyGroup>{opt_out}</PropertyGroup></Project>"))
    repo.init()
    require(f"Version={pin}" in repo.reference(), repo.reference())
    repo.check("pass")
    passed["project-opt-out"] = "ignored inactive PackageVersion"

    repo = new("lowercase")
    repo.write("Directory.Packages.props", props(MANAGED, items=entry.replace("Version=", "version=")))
    repo.init()
    require("Version" not in repo.reference(), repo.reference())
    repo.check("pass")
    passed["lowercase"] = "pass with lowercase version metadata"

    imported = f'<ItemGroup><PackageReference Include="{PACKAGE}" PrivateAssets="all" /></ItemGroup>'
    for name in ("global-reference", "imported-reference"):
        repo = new(name)
        if name == "global-reference":
            global_entry = entry.replace("PackageVersion ", "GlobalPackageReference ")
            repo.write("Directory.Packages.props", props(MANAGED, items=global_entry))
        else:
            repo.write("Directory.Packages.props", props(MANAGED, items=entry))
            original = repo.read("Directory.Build.props")
            repo.write("Directory.Build.props", original.replace("</Project>", imported + "</Project>"))
        originals = {path: repo.read(path) for path in (DOMAIN, "Directory.Build.props", "Directory.Packages.props")}
        repo.init()
        repo.init()
        require(all(repo.read(path) == text for path, text in originals.items()), name)
        repo.check("pass")
        passed[name] = "reused once, project and shared files unchanged"
    refused("incompatible-import", "Directory.Packages.props",
            props(MANAGED, items=entry + imported.replace('/>', 'ExcludeAssets="analyzers" />')),
            "evaluated PackageReference")

    repo = new("missing-import")
    repo.init()
    repo.write("Directory.Build.targets", '<Project><Import Project="missing.props" /></Project>')
    require("MSB4019" in repo.init(2), "lost evaluation stderr")
    message = repo.check("check-failed", "AR006")["message"]
    require("MSB4019" in message and "\n" not in message, message)
    passed["missing-import"] = "MSB4019 in init and check"

    other_version = alternate_version(feed, version)
    repo = new("release-drift")
    repo.write("Directory.Packages.props", props(MANAGED, items=entry))
    repo.init()
    changed = entry.replace("Include=", f"{release} Include=").replace(version, other_version)
    default = entry.replace("Include=", release.replace("==", "!=") + " Include=")
    repo.write("Directory.Packages.props", props(MANAGED, items=default + changed))
    require(version in repo.check("check-failed", "AR006")["message"], "Release version drift accepted")
    passed["release-drift"] = "check-failed AR006"

    for name in ("central-update", "override-update", "build-only-update"):
        repo = new(name)
        if name == "central-update":
            repo.write("Directory.Packages.props", props(MANAGED, items=entry))
        repo.init()
        condition = ''' Condition="'$(ChArchReport)' != ''"''' if name == "build-only-update" else ""
        repo.write("Directory.Build.targets", props(items=(
            f'<ItemGroup{condition}><PackageReference Update="{PACKAGE}" '
            f'VersionOverride="[{other_version}]" /></ItemGroup>'
        )))
        message = repo.check("check-failed", "AR006")["message"]
        require(version in message, message)
        if name == "build-only-update":
            assets = json.loads(repo.read("Shop.Domain/obj/project.assets.json"))
            require(f"{PACKAGE}/{other_version}" in assets["libraries"], "alternate package did not restore")
            require(f"resolved {other_version}" in message, message)
        passed[name] = "check-failed AR006"

    # Adding a local feed next to an existing one raises no NU1507. NuGet counts web sources only.
    repo = new("second-folder-feed", "cache-two")
    other = root / "other-feed"
    other.mkdir()
    repo.write("NuGet.Config", sources(("ch", feed), ("other", other)))
    repo.init()
    repo.check("pass")
    passed["second-folder-feed"] = "pass without source mapping"

    repo = new("no-feed", "cache-empty")
    repo.write("NuGet.Config", sources(("other", other)))
    repo.init()
    message = repo.check("check-failed", "AR006")["message"]
    require("NU1101" in message or "NU1102" in message or "NU1100" in message, message)
    passed["package-not-found"] = "check-failed with the NuGet error"
    return passed


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--feed", type=Path, help="Use packages built elsewhere, without a .NET 11 SDK")
    parser.add_argument("--record", action="store_true")
    args = parser.parse_args()
    if args.feed:
        # Prove that nothing here comes from .NET 11.
        installed = subprocess.check_output(["dotnet", "--list-runtimes"], text=True)
        installed += subprocess.check_output(["dotnet", "--list-sdks"], text=True)
        require(" 11." not in installed and not any(x.startswith("11.") for x in installed.splitlines()), installed)
        feed = args.feed.resolve()
    else:
        import sys

        sys.path.insert(0, str(HERE.parents[1] / "core/poc-core05"))
        import verify as core05

        shutil.rmtree(core05.WORK / "feed", ignore_errors=True)
        core05.pack()
        feed = core05.WORK / "feed"
    (cli,) = [p for p in feed.glob("CH.Architecture.*.nupkg") if PACKAGE not in p.name]
    version = cli.stem.removeprefix("CH.Architecture.")
    with TemporaryDirectory(prefix="central packages ") as tmp:
        root = Path(tmp)
        shutil.copytree(feed, root / "feed")
        tools = root / "tools"

        def new(name, cache="cache"):
            return Repository(root, name, root / "feed", tools, cache)

        setup = new("setup")
        setup.run(
            ["dotnet", "tool", "install", "CH.Architecture", "--version", version, "--tool-path", str(tools)]
        )
        require(setup.run(["ch-arch", "--version"]).strip() == version, "wrong CLI version")
        passed = cases(new, version, root / "feed", root)
    print(len(passed), "cases passed on the .NET 10 SDK with", version)
    evidence = json.dumps(dict(sdk="10.0.1xx", cases=passed), indent=2, sort_keys=True) + "\n"
    if args.record:
        SNAPSHOT.write_text(evidence)
    require(SNAPSHOT.read_text() == evidence, "Unexpected change to evidence")


if __name__ == "__main__":
    main()
