"""Use the existing 14K/L Roslyn probe with a fresh compiler capture."""
import json
from pathlib import Path
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent
FCIS = HERE.parents[1] / "fcis"


def capture(folder):
    project = folder / "Services"
    project.mkdir()
    shutil.copyfile(HERE / "Services.cs", project / "Services.cs")
    (project / "Services.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
        '<ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>')
    solution = folder / "Study.sln"
    # Keep the running SDK pinned when the temp directory lies outside the checkout.
    shutil.copyfile(FCIS / "poc-14k/global.json", folder / "global.json")
    subprocess.run(["dotnet", "new", "sln", "--format", "sln", "-n", "Study"], cwd=folder, check=True)
    subprocess.run(["dotnet", "sln", solution, "add", project / "Services.csproj"], cwd=folder, check=True)
    subprocess.run([sys.executable, "-B", FCIS / "poc-14o/solution.py", solution, folder / "capture"],
                   cwd=folder, check=True, timeout=240)
    entries = []
    for name in ("Calculate", "Persist", "Coordinate", "Fixed", "Hidden", "Mixed", "Unknown", "Recursive"):
        args = "System.Int32" + (",System.Func{System.Int32,System.Int32}" if name == "Unknown" else "")
        entries.append(dict(method=f"Services/M:BillingStudy.Services.{name}({args})",
                            scope="shell" if name in ("Persist", "Coordinate") else "decision"))
    config = folder / "entries.json"
    config.write_text(json.dumps(entries))
    raw = subprocess.check_output(["dotnet", FCIS / "poc-14k/bin/Release/net10.0/Probe.dll",
                                   folder / "capture/manifest.json", config], cwd=folder, timeout=120)
    result = json.loads(raw)
    if not result["complete"] or len(result["results"]) != len(entries):
        raise ValueError("incomplete service capture")
    return result["results"]
