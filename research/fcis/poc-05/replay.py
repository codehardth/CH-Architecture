"""Replay the POC-01 marked inputs and controls on the .NET 11 scanner."""

import csv
from pathlib import Path
import shutil
import json
from scan import ROOT, Graph, capture, index, decide

OLD = ROOT.parent / "poc-01"
LIMITS = dict(maxDepth=16, maxMethods=128)


def replay(work):
    source = json.loads((OLD / "cases.json").read_text())
    demo = work / "inputs"
    for proj in ("Cases", "Support"):
        (demo / proj).mkdir(parents=True)
        ref = (
            '<ItemGroup><ProjectReference Include="../Support/Support.csproj" /></ItemGroup>'
            if proj == "Cases"
            else ""
        )
        (demo / proj / f"{proj}.csproj").write_text(
            f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>{ref}</Project>\n'
        )
    shutil.copy2(OLD / "Lib.cs", demo / "Support/Lib.cs")
    # Only the CH analyzer runs. The second attribute is an inert local type for binding.
    (demo / "Support/Marker.cs").write_text(
        "namespace Purity.Contracts; public sealed class EnforcedPureAttribute : System.Attribute {}\n"
    )
    for name, case in source.items():
        if not name.isidentifier():
            raise ValueError(name)
        ext = ".g.cs" if name == "Generated" else ".cs"
        (demo / "Cases" / (name + ext)).write_text(case["source"])
    args = capture(demo / "Cases/Cases.csproj", work / "build")
    raw = index(args, demo, ["Cases", "Support"], [], work / "index")
    without = index(args, demo, ["Cases"], ["Support"], work / "binary")

    def entry(name):
        if name == "State":
            return "Cases::T:ProbeState.Case/declaration"
        if name == "StaticInitializer":
            return "Cases::T:ProbeStaticInitializer.Case/static-init"
        signature = f"Cases::M:Probe{name}.Case.F"
        matches = [
            n
            for n in raw["nodes"]
            if n == signature or n.startswith(signature + "(") and "/" not in n
        ]
        if len(matches) != 1:
            raise ValueError((name, matches))
        return matches[0]

    entries = {k: entry(k) for k in source}
    full = Graph(raw).analyze(entries, LIMITS)["entries"]
    opaque = Graph(without).analyze(entries, LIMITS)["entries"]
    with (OLD / "results/matrix.csv").open(encoding="utf-8-sig") as fp:
        baseline = {
            row["case"]: row["CH.Architecture status"] for row in csv.DictReader(fp)
        }
    rows = {}
    for name, case in source.items():
        o = full[name]
        entry_diagnostics = [
            f
            for f in raw["findings"]
            if f["direct"] and Path(f["site"]["file"]).name.split(".")[0] == name
        ]
        current = decide(entry_diagnostics)
        rows[name] = dict(
            truth=case["truth"],
            suite=case["suite"],
            historical=baseline.get(name, "unscored"),
            fileOnly11=current,
            referenceOnly=opaque[name]["status"],
            source=o["status"],
            reason=o["issues"][0]["detail"] if o["issues"] else "",
        )
    return rows
