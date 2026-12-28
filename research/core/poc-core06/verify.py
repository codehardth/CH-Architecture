"""Exercise the actual framework builds and consume the package pair from this commit."""

import argparse
from contextlib import contextmanager
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

from boundaries import (
    ROOT,
    HERE,
    CORES,
    PROJECTS,
    RULES,
    SKIP,
    Rejected,
    evaluate,
    inventory,
    native,
    policy,
    require,
    run,
)

POLICY = HERE / "architecture.yaml"
SNAPSHOT = HERE / "results/evidence.json"
LIVE = HERE / ".work/report.json"
CLOCK = "public static System.DateTime Read() => System.DateTime.UtcNow;"
CALLBACK = "public static int Call(System.Func<int> next) => next();"
IO = "public static string Read(string path) => System.IO.File.ReadAllText(path);"


def install(work):
    package = ROOT / "research/core/poc-core05"
    feed = work / "feed"
    version = run(["dotnet", "msbuild", "-getProperty:Version"], package / "Cli").strip()
    for name in ("Analyzer", "Cli"):
        run(["dotnet", "restore", "--locked-mode"], package / name)
        run(
            ["dotnet", "pack", "-c", "Release", "--no-restore", "-o", str(feed)],
            package / name,
        )
    print("Testing both packages", version, flush=True)
    # Neither a global tool nor a same-version package cached by an earlier run can satisfy this test.
    env = dict(
        os.environ,
        NUGET_PACKAGES=str(work / "cache"),
        DOTNET_CLI_HOME=str(work / "home"),
        DOTNET_NOLOGO="1",
    )
    run(
        [
            "dotnet",
            "tool",
            "install",
            "CH.Architecture",
            "--version",
            version,
            "--source",
            str(feed),
            "--tool-path",
            str(work / "tools"),
        ],
        work,
        env,
    )
    cli = work / "tools/ch-arch"
    require(
        run([cli, "--version"], work, env).strip() == version,
        "Installed a different CLI",
    )
    return cli, env


def copy_sources(work):
    root = work / "repo"
    for name in (*PROJECTS, "src/CH.Purity"):
        shutil.copytree(ROOT / name, root / name, ignore=shutil.ignore_patterns(*SKIP))
    for name in (
        ".editorconfig",
        ".globalconfig",
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
    ):
        # Include the shared configuration inherited above each POC.
        for directory in (Path("."), Path("research"), Path("research/core")):
            path = directory / name
            if (ROOT / path).is_file():
                shutil.copy2(ROOT / path, root / path)
    (root / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/><add key="ch" value="../feed"/></packageSources></configuration>'
    )
    return root


def initialize(root, path, cli, env):
    project = root / path
    directory = project.parent.parent
    # Only after auditing and building the original source reference. Avoid running two
    # copies of the same Roslyn analyzer in the second, package-based compilation.
    doc = ET.parse(project)
    refs = doc.findall("ItemGroup/ProjectReference")
    require(len(refs) == 1 and refs[0].get("OutputItemType") == "Analyzer", path)
    for group in doc.findall("ItemGroup"):
        if refs[0] in group:
            group.remove(refs[0])
    doc.write(project, encoding="unicode")
    run(
        [cli, "init", "--template", "fcis", "--project", "Core/Core.csproj"],
        directory,
        env,
    )


def scan(root, path, cli, env):
    directory = (root / path).parent.parent
    result = subprocess.run(
        [cli, "check", "--format", "json"],
        cwd=directory,
        env=env,
        text=True,
        capture_output=True,
        timeout=300,
    )
    require(not result.stderr, result.stderr[-500:])
    doc = json.loads(result.stdout)
    status = doc["status"]
    require(
        doc["schema"] == "ch.architecture/1"
        and doc["project"] == "Core/Core.csproj"
        and result.returncode
        == doc["exit"]
        == {"pass": 0, "block": 1, "check-failed": 2, "review": 3}[status],
        doc,
    )
    require(doc["covered"] == ([] if status == "check-failed" else RULES), doc)
    if status != "pass":
        issue = doc["diagnostics"][0]
        raise Rejected(
            issue["id"],
            f"{path} · {issue.get('file', path)}:{issue.get('line', 0)} {issue['message']}",
            status,
        )
    require(not doc["diagnostics"], doc)
    return doc


@contextmanager
def edit(path, text):
    old = path.read_bytes() if path.exists() else None
    try:
        path.write_text(text)
        yield
    finally:
        if old is None:
            path.unlink(missing_ok=True)
        else:
            path.write_bytes(old)


def reject(probes, name, expected, check, detail=None):
    try:
        check()
    except Rejected as e:
        require((e.status, e.rule) == expected, f"{name} expected {expected}, got {e}")
        if detail:
            require(detail in e.detail, f"{name} wrong evidence: {e}")
        probes[name] = dict(status=e.status, rule=e.rule)
        print("Caught", name, e.status, e.rule, flush=True)
        return
    raise Rejected("AR006", f"Undetected mutation: {name}")


def canary(root, projects, probes):
    """Execution telemetry alone cannot reveal an analyzer that runs but reports nothing."""
    path = CORES[2]
    with edit(
        (root / path).parent / "ClockCanary.cs",
        "public static class ClockCanary { " + CLOCK + " }\n",
    ):
        reject(
            probes,
            "native-clock",
            ("block", "FC012"),
            lambda: native(root, path, projects[path]),
            "ClockCanary.cs:1",
        )


def differences(old, new, path=""):
    if isinstance(old, dict) and isinstance(new, dict):
        for key in sorted(old.keys() | new.keys()):
            where = f"{path} > {key}" if path else key
            if key not in new:
                yield f"{where} missing"
            elif key not in old:
                yield f"{where} added"
            else:
                yield from differences(old[key], new[key], where)
    elif old != new:
        if isinstance(old, list) and isinstance(new, list):
            added = [x for x in new if x not in old]
            removed = [x for x in old if x not in new]
            if added or removed:
                yield f"{path} added {added} removed {removed}"
                return
        yield f"{path} was {old} now {new}"


def compare(recorded, actual):
    changes = list(differences(recorded, actual))
    if changes:
        detail = "Snapshot differs. " + " | ".join(changes[:10])
        if len(changes) > 10:
            detail += f" | and {len(changes) - 10} more"
        raise Rejected("AR006", detail)


def challenge_graph(root, projects, observed, probes):
    path = CORES[2]
    file = root / path
    original = file.read_text()

    def graph():
        evaluate(root, path, projects[path])

    def project(body):
        return edit(file, original.replace("</Project>", body + "</Project>"))

    # Perturb the evaluated graph, including an imported edge and a source-only dependency.
    with edit(
        root / "research/core/poc-core03/Directory.Build.targets",
        """<Project><ItemGroup>
        <ProjectReference Include="../Shell/Shell.csproj" Condition="'$(Configuration)' == 'Release'"/>
        </ItemGroup></Project>""",
    ):
        reject(probes, "imported-shell-edge", ("block", "AR004"), graph)
    with project('<ItemGroup><Compile Include="../Shell/Program.cs" /></ItemGroup>'):
        reject(probes, "linked-shell-source", ("block", "AR003"), graph)
    with project('<ItemGroup><Compile Remove="Gate.cs" /></ItemGroup>'):
        reject(probes, "excluded-source", ("block", "AR003"), graph)
    with project(
        '<ItemGroup><PackageReference Include="YamlDotNet" Version="[18.1.2]" /></ItemGroup>'
    ):
        reject(probes, "package-in-core", ("block", "AR004"), graph)
    with project(
        '<ItemGroup><ProjectReference Remove="@(ProjectReference)" /></ItemGroup>'
    ):
        reject(
            probes,
            "removed-source-analyzer",
            ("check-failed", "AR006"),
            graph,
            "unexpected analyzer wiring",
        )
    with edit(
        file,
        original.replace(
            'ReferenceOutputAssembly="false"', 'ReferenceOutputAssembly="true"'
        ),
    ):
        reject(probes, "analyzer-as-runtime", ("block", "AR004"), graph)
    shell = "research/core/poc-core03/Shell/Shell.csproj"
    content = (root / shell).read_text()
    for name, changed in [
        (
            "shell-framework",
            content.replace(
                "</Project>",
                '<ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" /></ItemGroup></Project>',
            ),
        ),
        (
            "shell-web-sdk",
            content.replace('"Microsoft.NET.Sdk"', '"Microsoft.NET.Sdk.Web"'),
        ),
    ]:
        require(changed != content, name)
        with edit(root / shell, changed):
            reject(
                probes,
                name,
                ("block", "AR004"),
                lambda: evaluate(root, shell, projects[shell]),
                "Microsoft.AspNetCore.App",
            )
    with edit(file.parent / "Extra.csproj", '<Project Sdk="Microsoft.NET.Sdk"/>'):
        reject(
            probes,
            "unmapped-project",
            ("block", "AR003"),
            lambda: inventory(root, projects),
        )
    with project("""<Target Name="Drop" BeforeTargets="CoreCompile"><ItemGroup>
       <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'Analyzer'" />
       </ItemGroup></Target>"""):
        graph()
        reject(
            probes,
            "removed-before-compile",
            ("check-failed", "AR006"),
            lambda: native(root, path, projects[path]),
            "missing or suppressed rule telemetry",
        )
    with project("""<Target Name="Leak" BeforeTargets="CoreCompile"><ItemGroup>
       <ReferencePathWithRefAssemblies Include="../../poc-core01/Analyzer/bin/Release/net11.0/Analyzer.dll" />
       </ItemGroup></Target>"""):
        graph()
        reject(
            probes,
            "late-binary",
            ("block", "AR004"),
            lambda: native(root, path, projects[path]),
            "non-platform compiler references ['Analyzer']",
        )
    with edit(
        file.parent / "Pattern.cs",
        'internal static partial class Pattern { [System.Text.RegularExpressions.GeneratedRegex("a+b")] '
        "public static partial System.Text.RegularExpressions.Regex Match(); }\n",
    ):
        reject(
            probes,
            "generator-in-core",
            ("review", "FC012G"),
            lambda: native(root, path, projects[path]),
            "in generated code",
        )
    # The rules still execute and leave telemetry here. Only the canary shows they went silent.
    rules = root / "src/CH.Purity/CoreAnalyzer.cs"
    entry = "        var op = c.Operation;\n"
    code = rules.read_text()
    require(code.count(entry) == 1, "Cannot locate analyzer entry point")
    with edit(
        rules,
        code.replace(
            entry, entry + "        if (op.Kind != OperationKind.None) return;\n"
        ),
    ):
        reject(
            probes,
            "silent-analyzer",
            ("check-failed", "AR006"),
            lambda: canary(root, projects, {}),
            "Undetected mutation: native-clock",
        )
    stale = json.loads(json.dumps(observed))
    stale[path]["sources"].remove("research/core/poc-core03/Core/Gate.cs")
    reject(
        probes,
        "stale-snapshot",
        ("check-failed", "AR006"),
        lambda: compare(dict(projects=stale), dict(projects=observed)),
        f"projects > {path} > sources added ['research/core/poc-core03/Core/Gate.cs']",
    )
    weakened = POLICY.read_text().replace("role: core", "role: shell", 1)
    reject(
        probes, "relabelled-core", ("check-failed", "SPEC004"), lambda: policy(weakened)
    )
    reject(
        probes,
        "duplicate-version",
        ("check-failed", "SPEC002"),
        lambda: policy(POLICY.read_text() + "version: 1\n"),
    )


def challenge_cli(root, cli, env, probes):
    for path, name, body, rule in zip(
        CORES,
        ["clock", "callback", "io"],
        [CLOCK, CALLBACK, IO],
        ["FC012", "FC012U", "FC012"],
        strict=True,
    ):
        with edit(
            (root / path).parent / "Probe.cs",
            "internal static class Probe {\n" + body + "\n}\n",
        ):
            # All three projects promote warnings to errors. FC012U remains an unresolved operation.
            reject(
                probes,
                name,
                ("block", rule),
                lambda: scan(root, path, cli, env),
                "Core/Probe.cs:2",
            )
    path = CORES[2]
    file = root / path

    def check():
        scan(root, path, cli, env)

    with edit(
        file.parent / "Hidden.g.cs",
        "// <auto-generated/>\n#pragma warning disable FC012\ninternal static class Hidden { "
        + CLOCK
        + " }\n",
    ):
        reject(
            probes,
            "suppressed-generated-clock",
            ("check-failed", "AR006"),
            check,
            "Core/Hidden.g.cs",
        )
    with edit(
        file,
        file.read_text().replace(
            "</Project>",
            "<PropertyGroup><NoWarn>FC012</NoWarn></PropertyGroup></Project>",
        ),
    ):
        reject(probes, "no-warn", ("check-failed", "AR006"), check, "FC012")
    with edit(
        file,
        file.read_text().replace(
            "</Project>",
            """<Target Name="Drop" BeforeTargets="CoreCompile">
        <ItemGroup><Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'CH.Architecture.Purity'" /></ItemGroup>
        </Target></Project>""",
        ),
    ):
        reject(
            probes,
            "removed-package-analyzer",
            ("check-failed", "AR006"),
            check,
            "Missing analyzer execution evidence",
        )
    for path in CORES:
        scan(root, path, cli, env)


def verify(record, checks_only):
    projects = policy(POLICY.read_text())
    inventory(ROOT, projects)
    graph = {path: evaluate(ROOT, path, spec) for path, spec in projects.items()}
    print(len(graph), "evaluated project inventories matched", flush=True)
    observed = {path: native(ROOT, path, projects[path]) for path in CORES}
    print("Source analyzer verified on all three builds", flush=True)
    probes = {}
    with TemporaryDirectory(prefix="self-host-") as tmp:
        work = Path(tmp)
        cli, env = install(work)
        root = copy_sources(work)
        canary(root, projects, probes)
        if not checks_only:
            challenge_graph(root, projects, graph, probes)
        reports = {}
        for path in CORES:
            initialize(root, path, cli, env)
            for source in graph[path]["sources"]:
                require(
                    (root / source).read_bytes() == (ROOT / source).read_bytes(),
                    f"Changed source {source}",
                )
            reports[path] = scan(root, path, cli, env)
            print("Installed CLI passed", path, flush=True)
        if not checks_only:
            challenge_cli(root, cli, env, probes)
    result = dict(
        status="pass",
        projects=graph,
        compilerCoverage=observed,
        cli=reports,
        mutations=probes,
    )
    if not checks_only:
        if record:
            SNAPSHOT.write_text(json.dumps(result, sort_keys=True, indent=2) + "\n")
        else:
            try:
                compare(json.loads(SNAPSHOT.read_text()), result)
            except Rejected as e:
                e.actual = result
                raise
    return result


def main():
    parser = argparse.ArgumentParser()
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument(
        "--check",
        action="store_true",
        help="Evaluate and scan with one injected clock read, without the full mutation suite",
    )
    modes.add_argument(
        "--record",
        action="store_true",
        help="Record evidence only after all probes pass",
    )
    args = parser.parse_args()
    LIVE.parent.mkdir(exist_ok=True)
    LIVE.unlink(missing_ok=True)
    try:
        report = verify(args.record, args.check)
    except Rejected as e:
        report = dict(status=e.status, rule=e.rule, detail=e.detail)
        if e.actual is not None:
            report["actual"] = e.actual
    except Exception as e:
        report = dict(
            status="check-failed", rule="AR006", detail=f"{type(e).__name__} · {e}"
        )
    LIVE.write_text(json.dumps(report, sort_keys=True, indent=2) + "\n")
    print(report["status"], report.get("rule", ""), report.get("detail", ""))
    return {"pass": 0, "block": 1, "check-failed": 2, "review": 3}[report["status"]]


if __name__ == "__main__":
    sys.exit(main())
