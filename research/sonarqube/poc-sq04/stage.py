"""Write the labeled C# cases as one Core project that both tools can read."""

import hashlib
import json
from pathlib import Path

import yaml

FCIS = Path(__file__).resolve().parents[2] / "fcis"
VERSION = "0.1.0-preview.0"


def cases():
    """Return name -> (label, source). Labels were written before either tool ran."""
    found = {}
    for name, case in json.loads((FCIS / "poc-01/cases.json").read_text()).items():
        found["purity/" + name] = (case["truth"], case["source"])
    probes = yaml.safe_load((FCIS / "poc-06/cases.yaml").read_text())["probes"]
    for name, probe in probes.items():
        # The same wrapper as POC-06.
        source = (
            "using System; using System.Collections.Generic;\n"
            f"namespace Extra{name};\npublic class Case {{\n  {probe['code']}\n}}\n"
        )
        found["ownership/" + name] = (probe["expect"], source)
    return found


def fingerprint():
    """Identify the labels and sources that a scan used."""
    return hashlib.sha256(json.dumps(cases(), sort_keys=True).encode()).hexdigest()


def stage(root, installed):
    """Create the solution folder. `installed` adds the analyzer package to Core."""
    package = (
        f'<PackageReference Include="CH.Architecture.Purity" Version="[{VERSION}]" PrivateAssets="all" />'
        if installed
        else ""
    )
    files = {
        "architecture.yaml": "version: 1\nprofile: fcis-core\nproject: Core/Core.csproj\nunresolved: review\n",
        "Core/Core.csproj": f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable>
    <UseSharedCompilation>false</UseSharedCompilation>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="../Support/Support.csproj" />{package}</ItemGroup>
</Project>
""",
        "Support/Support.csproj": """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><SonarQubeExclude>true</SonarQubeExclude></PropertyGroup>
</Project>
""",
        "Support/Lib.cs": (FCIS / "poc-01/Lib.cs").read_text(encoding="utf-8-sig")
        + "\nnamespace Purity.Contracts { public sealed class EnforcedPureAttribute : System.Attribute {} }\n",
    }
    for name, (_, source) in cases().items():
        # Generated is a fixture for generated code, which both tools treat separately.
        files[f"Core/{name}{'.g' if name == 'purity/Generated' else ''}.cs"] = source
    for name, text in files.items():
        path = Path(root) / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text)
