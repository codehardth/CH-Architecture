"""Stage only fixture inputs. Keep CH outputs and the oracle outside the scan root."""

import csv
import hashlib
import json
from pathlib import Path
import runpy
import subprocess
import sys
from contextlib import chdir
import xml.etree.ElementTree as ET

import yaml

ROOT = Path(__file__).resolve().parent
RESEARCH = ROOT.parents[1]
WORK = ROOT / ".work"
SCAN = WORK / "src"


def poc_root(poc):
    track = "database" if poc == "db01" else "fcis"
    return RESEARCH / track / f"poc-{poc}"


def source(poc, name):
    return (poc_root(poc) / name).read_text(encoding="utf-8-sig")


def records(poc, name, key):
    return {
        r[key]: r for r in csv.DictReader(source(poc, "results/" + name).splitlines())
    }


def put(name, data):
    path = SCAN / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(data)
    return name


def load_run(poc):
    with chdir(poc_root(poc)):
        sys.path.insert(0, str(Path.cwd()))
        try:
            return runpy.run_path("run.py")
        finally:
            sys.path.pop(0)


def stage():
    SCAN.mkdir(parents=True, exist_ok=False)
    rows = {}

    def register(poc, name, truth, decision, files):
        key = poc + "/" + name
        assert key not in rows and files
        rows[key] = dict(truth=truth, ch=decision, files=files)

    packages = ET.fromstring(source("db01", "Inspector.csproj")).findall(
        ".//PackageReference"
    )
    put(
        "Probes.csproj",
        """<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup><TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable><UseSharedCompilation>false</UseSharedCompilation>
    <EnableNETAnalyzers>false</EnableNETAnalyzers></PropertyGroup><ItemGroup>
    """
        + "".join(ET.tostring(p, encoding="unicode") for p in packages)
        + """
    <ProjectReference Include="../support/Support.csproj" />
    </ItemGroup></Project>""",
    )
    put(
        "../support/Support.csproj",
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
        "<TargetFramework>net11.0</TargetFramework><SonarQubeExclude>true</SonarQubeExclude>"
        "</PropertyGroup></Project>",
    )
    put(
        "../support/Lib.cs",
        source("01", "Lib.cs") + """
namespace Purity.Contracts { public sealed class EnforcedPureAttribute : System.Attribute {} }
namespace Vendor { public sealed record Row(int Id); }
namespace Shop.Infrastructure {
    [System.ComponentModel.DataAnnotations.Schema.Table("orders")]
    public record OrderRow(int Id);
    public static class Store { public static int Read() => 1; }
}
namespace Shop.Core { public static class Logic { public static int Decide(int n)=> n*2; } }
""",
    )
    prior = records("05", "replay.csv", "case")
    for name, case in json.loads(source("01", "cases.json")).items():
        suffix = ".g.cs" if name == "Generated" else ".cs"
        path = put("purity/" + name + suffix, case["source"])
        register("01", name, case["truth"], prior[name]["source"], [path])
    union = json.loads(source("03", "results/evidence.json"))["cases"]
    for i, (name, c) in enumerate(load_run("03")["inputs"]().items()):
        files = [
            put(f"union/{name}/{layer}.cs", c[layer].replace("Shop.", f"Trial{i}."))
            for layer in ("Core", "Shell")
        ]
        ids = union[name]["expected"]
        expected = "pass" if not ids else "review" if ids == ["FC012U"] else "block"
        register("03", name, expected, union[name]["decision"], files)
    probes, expected, history = load_run("06")["inputs"]()
    actual = records("06", "matrix.csv", "case")
    for name, code in probes.items():
        if name not in history:
            register(
                "06",
                name,
                expected[name],
                actual[name]["candidate"],
                [put(f"ownership/{name}.cs", code)],
            )
    db = yaml.safe_load(source("db01", "cases.yaml"))
    normal = json.loads(source("db01", "results/evidence.json"))["normal"]
    for i, (name, probe) in enumerate(load_run("db01")["csharp"](db["dotnet"]).items()):
        code = probe["source"].replace("namespace Shop.", f"namespace TrialDb{i}.")
        register(
            "db01",
            name,
            db["dotnet"][name]["expect"],
            normal[name]["status"],
            [put(f"db/{name}.cs", code)],
        )
    for name, probe in db["typescript"].items():
        folder = f"ts/db/{name}/"
        put(folder + "Infrastructure.ts", "export function read():number {return 1;}")
        register(
            "db01",
            name,
            probe["expect"],
            normal[name]["status"],
            [put(folder + "probe.ts", probe["code"])],
        )
    put("ts/tsconfig.json", source("08", "tsconfig.json"))
    (SCAN / "ts/node_modules").symlink_to(
        poc_root("08") / "node_modules", target_is_directory=True
    )
    put(
        "ts/jsx.d.ts",
        "declare namespace JSX { interface IntrinsicElements {span:{children?:unknown};button:{children?:unknown;onClick?:()=>void}} }\n",
    )
    frontend = records("08", "decisions.csv", "probe")
    for name, (group, truth, code, *helper) in yaml.safe_load(
        source("08", "cases.yaml")
    ).items():
        folder = f"ts/ui/{name}/"
        files = [
            put(folder + ("entry.tsx" if group == "react" else "entry.ts"), code + "\n")
        ]
        if helper:
            files.append(put(folder + "helper.ts", helper[0] + "\n"))
        register("08", name, truth, frontend[name]["ch"], files)
    (SCAN / "modules").mkdir()
    subprocess.run(
        ["node", str(ROOT / "modules.mjs")], cwd=SCAN / "modules", check=True
    )
    for item in csv.DictReader(source("07", "results/decisions.csv").splitlines()):
        if item["policy"] == "normal":
            register(
                "07",
                item["case"],
                item["expected"],
                item["dependency-cruiser"],
                ["modules/" + item["source"]],
            )
    subprocess.run(
        [str(poc_root("08") / "node_modules/.bin/tsc"), "-p", "ts"], cwd=SCAN, check=True
    )
    assert len(rows) == 301
    for row in rows.values():
        row["hashes"] = [
            hashlib.sha256((SCAN / f).read_bytes()).hexdigest() for f in row["files"]
        ]
    (WORK / "manifest.json").write_text(json.dumps(rows, indent=2))


if __name__ == "__main__":
    stage()
