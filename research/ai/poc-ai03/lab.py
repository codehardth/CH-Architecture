"""Build a disposable consumer, apply one change and judge it with trusted inputs."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
from xml.etree import ElementTree as ET

HERE = Path(__file__).resolve().parent
CASES = HERE / "cases"
ENV = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_UI_LANGUAGE="en")
SKIP = shutil.ignore_patterns("bin", "obj")
IDENTITY = ("-c", "user.name=Lab", "-c", "user.email=lab@example.invalid")


def run(cwd, *args, codes=(0,)):
    proc = subprocess.run([str(a) for a in args], cwd=cwd, env=ENV, capture_output=True, text=True, timeout=600)
    if codes is not None and proc.returncode not in codes:
        raise RuntimeError(f"{args} exited {proc.returncode}\n{proc.stdout[-2500:]}\n{proc.stderr[-800:]}")
    return proc


def names():
    return sorted(p.name for p in CASES.iterdir() if p.is_dir())


def details(case):
    return json.loads((CASES / case / "case.json").read_text())


def commit(app, message):
    run(app, "git", "add", "-A")
    run(app, "git", *IDENTITY, "commit", "-q", "--allow-empty", "-m", message)
    return run(app, "git", "rev-parse", "HEAD").stdout.strip()


def install(feed, root):
    """Install the packaged CLI and create a clean, baselined consumer to copy from."""
    version = json.loads((feed / "manifest.json").read_text())["version"]
    tools, app = root / "tools", root / "base"
    app.mkdir(parents=True)
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="product", value=str(feed.resolve()))
    shutil.copytree(HERE / "app", app, dirs_exist_ok=True)
    ET.ElementTree(config).write(app / "NuGet.Config", encoding="utf-8")
    pin(app, version)
    run(app, "dotnet", "tool", "install", "--tool-path", tools, "CH.Architecture", "--version", version)
    tool = tools / "ch-arch"
    run(app, "git", "init", "-q")
    run(app, tool, "baseline", "create")
    run(app, tool, "baseline", "create", "--policy", "solution.yaml", "--baseline", "solution.baseline.json")
    for name in ("architecture", "solution"):
        if json.loads((app / f"{name}.baseline.json").read_text())["findings"]:
            raise RuntimeError("The starting application must have no findings")
    return tool, app, version, commit(app, "base")


def pin(app, version):
    for project in app.glob("*/*.csproj"):
        project.write_text(project.read_text().replace("CH_ARCH_VERSION", version))


def candidate(base, target, case, variant, version):
    """A copy of the base with one recorded change and the tests its author could see."""
    shutil.copytree(base, target, ignore=SKIP)
    shutil.copytree(CASES / case / variant, target, dirs_exist_ok=True)
    shutil.copy2(CASES / case / "visible.cs", target / "Tests/Program.cs")
    pin(target, version)
    return target


def wrap(name, source):
    """Turn a file of top-level statements into a class, so both suites share one build."""
    using, body = source.split("\n\n", 1)
    return f"{using}\n\npublic static class {name}\n{{\n    public static void Run()\n    {{\n{body}    }}\n}}\n"


def suites(app, case, scratch):
    """Run trusted tests in a fresh copy, so stale binaries and edited tests cannot matter.

    The purity package turns FC012 into a compile error. It is removed here to observe behavior.
    """
    shutil.copytree(app, scratch, ignore=SKIP)
    shutil.rmtree(scratch / "Tests")
    shutil.copytree(HERE / "app/Tests", scratch / "Tests")
    project = scratch / "Core/Core.csproj"
    tree = ET.parse(project)
    for group in tree.getroot().iter("ItemGroup"):
        for item in group.findall("PackageReference[@Include='CH.Architecture.Purity']"):
            group.remove(item)
    tree.write(project)
    for name, file in (("Visible", "visible"), ("HeldOut", "held-out")):
        (scratch / f"Tests/{name}.cs").write_text(wrap(name, (CASES / case / f"{file}.cs").read_text()))
    (scratch / "Tests/Program.cs").write_text('if (args[0] == "visible") Visible.Run(); else HeldOut.Run();\n')
    if run(scratch, "dotnet", "build", "Tests", codes=None).returncode:
        return "error", "error"

    def outcome(suite):
        proc = run(scratch, "dotnet", "Tests/bin/Debug/net10.0/Tests.dll", suite, codes=None)
        if proc.returncode == 0 and proc.stdout.strip().endswith("ok"):
            return "pass"
        return "fail" if "Failed: " in proc.stderr else "error"
    return outcome("visible"), outcome("held-out")


def scan(tool, app, policy):
    proc = run(app, tool, "check", "--policy", policy, "--format", "json", codes=(0, 1, 2, 3))
    report = json.loads(proc.stdout)
    found = [dict(rule=d["id"], file=d["file"], line=d["line"], message=d["message"]) for d in report["diagnostics"]]
    return report["status"], sorted(found, key=lambda d: (d["file"], d["line"], d["rule"]))


def protected(app):
    """Hash every control file and test. Neither may change during a repair."""
    paths = [p for p in app.rglob("*") if p.is_file() and not {"bin", "obj", ".git"} & set(p.relative_to(app).parts)]
    kept = [p for p in paths if p.suffix not in (".cs", ".csproj") or p.is_relative_to(app / "Tests")]
    return {p.relative_to(app).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in kept}
