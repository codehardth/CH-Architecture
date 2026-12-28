"""Observe the Release project graph and the compiler that actually built Core."""

import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from urllib.parse import unquote, urlparse

import yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
PROJECTS = tuple(f"research/core/poc-core{i:02}" for i in range(1, 6))
CORES = tuple(f"{p}/Core/Core.csproj" for p in PROJECTS[:3])
ANALYZER = "research/core/poc-core01/Analyzer/Analyzer.csproj"
RULES = ["FC012", "FC012U"]
TARGETS = "research/core/poc-core05/Analyzer/CH.Architecture.Purity.targets"
SKIP = {"bin", "obj", ".work", "__pycache__"}


class Rejected(Exception):
    def __init__(self, rule, detail, status="check-failed"):
        self.rule = rule
        self.status = status
        self.detail = detail
        self.actual = None
        super().__init__(f"{status} {rule} · {detail}")


def require(ok, detail, rule="AR006", status="check-failed"):
    if not ok:
        raise Rejected(rule, detail, status)


def run(args, cwd, env=None):
    result = subprocess.run(
        args, cwd=cwd, env=env, capture_output=True, text=True, timeout=300
    )
    require(
        result.returncode == 0,
        f"{args[0]} {args[1]} failed\n{result.stdout[-1400:]}{result.stderr[-300:]}",
    )
    return result.stdout


class Unique(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        mapping = super().construct_mapping(node, deep)
        require(len(mapping) == len(node.value), "duplicate mapping key", "SPEC002")
        return mapping


def policy(text):
    data = yaml.load(text, Loader=Unique)
    require(
        set(data) == {"version", "projects"}
        and type(data["version"]) is int
        and data["version"] == 1,
        "invalid self-host policy",
        "SPEC003",
    )
    projects = data["projects"]
    for path, spec in projects.items():
        require(
            set(spec) <= {"role", "references", "links", "packages", "frameworks", "target"}
            and spec["role"] in {"core", "shell", "tests", "analyzer"}
            and spec.get("target", "net11.0") in {"net10.0", "net11.0"},
            path,
            "SPEC003",
        )
        for key in ("references", "links", "packages", "frameworks"):
            values = spec.get(key, [])
            require(
                type(values) is list
                and all(isinstance(v, str) and v for v in values)
                and len(values) == len(set(values)),
                f"{path} {key}",
                "SPEC004",
            )
        require(all(p in projects for p in spec.get("references", [])), path, "SPEC004")
        if spec["role"] == "core":
            require(
                not spec.get("references")
                and not spec.get("packages")
                and not spec.get("frameworks")
                and all(
                    p == "research/core/poc-core02/Core/*.cs" and path == CORES[2]
                    for p in spec.get("links", [])
                ),
                f"Core cannot allow runtime references or Shell sources: {path}",
                "SPEC004",
            )
    require(
        sorted(p for p, s in projects.items() if s["role"] == "core") == list(CORES),
        "all three Core projects must stay in scope",
        "SPEC004",
    )
    return projects


def inventory(root, projects):
    found = {
        str(p.relative_to(root))
        for name in PROJECTS
        for p in (root / name).rglob("*.csproj")
        if not SKIP.intersection(p.relative_to(root).parts)
    }
    require(
        found == set(projects),
        f"Project inventory differs: {sorted(found ^ set(projects))}",
        "AR003",
        "block",
    )


def sources(root, path, spec, items):
    folder = (root / path).parent
    expected = {
        p.resolve()
        for p in folder.rglob("*.cs")
        if not SKIP.intersection(p.relative_to(folder).parts)
    }
    for pattern in spec.get("links", []):
        linked = list(root.glob(pattern))
        require(
            linked and all(p.is_file() for p in linked),
            f"Missing link {pattern}",
            "AR003",
            "block",
        )
        expected.update(p.resolve() for p in linked)
    actual = [Path(item["FullPath"]).resolve() for item in items["Compile"]]
    # SDK-generated files are covered by the analyzer. They are not repository source.
    actual = [p for p in actual if not p.is_relative_to(folder / "obj")]
    require(
        expected
        and len(actual) == len(expected)
        and set(actual) == expected
        and all(p.is_relative_to(root) for p in expected),
        f"{path} compile inventory differs: {sorted(str(p) for p in set(actual)^expected)}",
        "AR003",
        "block",
    )
    return sorted(p.relative_to(root).as_posix() for p in actual)


def evaluate(root, path, spec):
    project = root / path
    command = [
        "dotnet",
        "msbuild",
        project.name,
        "-p:Configuration=Release",
        "-getProperty:TargetFramework,TreatWarningsAsErrors,RunAnalyzers,RunAnalyzersDuringBuild",
        "-getItem:ProjectReference,PackageReference,FrameworkReference,Reference,Compile,Analyzer",
    ]
    data = json.loads(run(command, project.parent))
    props, items = data["Properties"], data["Items"]
    require(
        props["TargetFramework"] == spec.get("target", "net11.0")
        and props["TreatWarningsAsErrors"] == "true",
        f"{path} expected {spec.get('target', 'net11.0')} and warnings as errors",
    )
    references, analyzers = [], []
    for item in items["ProjectReference"]:
        target = Path(item["FullPath"]).resolve()
        require(
            target.is_relative_to(root), f"{path} external project", "AR004", "block"
        )
        edge = target.relative_to(root).as_posix()
        if item.get("OutputItemType") == "Analyzer":
            require(
                item.get("ReferenceOutputAssembly", "").lower() == "false",
                f"{path} analyzer is a runtime dependency",
                "AR004",
                "block",
            )
            analyzers.append(edge)
        else:
            references.append(edge)
    core = spec["role"] == "core"
    require(
        sorted(references) == sorted(spec.get("references", [])),
        f"{path} unexpected project edges {references}",
        "AR004",
        "block",
    )
    require(
        analyzers == ([ANALYZER] if core else []),
        f"{path} unexpected analyzer wiring {analyzers}",
    )
    require(
        not any(i.get("IsImplicitlyDefined") != "true" for i in items["Analyzer"]),
        f"{path} unexpected explicit analyzer",
    )
    if core:
        require(
            all(
                props[k].lower() != "false"
                for k in ["RunAnalyzers", "RunAnalyzersDuringBuild"]
            ),
            f"{path} analyzers disabled",
        )
    packages = sorted(x["Identity"] for x in items["PackageReference"])
    binaries = sorted(x["Identity"] for x in items["Reference"])
    expected = (
        ["Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp"]
        if spec["role"] == "analyzer"
        else []
    )
    require(
        packages == sorted(spec.get("packages", [])) and binaries == expected,
        f"{path} unexpected packages or assemblies {packages} {binaries}",
        "AR004",
        "block",
    )
    # Catch both an explicit reference and one implied by another SDK, such as Microsoft.NET.Sdk.Web.
    frameworks = sorted(x["Identity"] for x in items["FrameworkReference"])
    require(
        frameworks == sorted(["Microsoft.NETCore.App", *spec.get("frameworks", [])]),
        f"{path} unexpected shared frameworks {frameworks}",
        "AR004",
        "block",
    )
    return dict(
        role=spec["role"],
        frameworks=frameworks,
        references=sorted(references),
        analyzers=analyzers,
        packages=packages,
        binaries=binaries,
        sources=sources(root, path, spec, items),
    )


def native(root, path, spec):
    project = root / path
    with TemporaryDirectory() as directory:
        report = Path(directory) / "compiler.sarif"
        evaluated = Path(directory) / "build.json"
        # Collect telemetry only. These targets do not add an analyzer.
        args = [
            "dotnet",
            "build",
            project.name,
            "-c",
            "Release",
            "--no-incremental",
            "-m:1",
            f"-p:CustomAfterMicrosoftCommonTargets={root/TARGETS}",
            f"-p:ChArchProject={project}",
            f"-p:ChArchReport={report}",
            "-getItem:Compile,Analyzer,ReferencePathWithRefAssemblies",
            f"-getResultOutputFile:{evaluated}",
        ]
        result = subprocess.run(
            args, cwd=project.parent, capture_output=True, text=True, timeout=180
        )
        require(
            report.exists(),
            f"{path} no compiler report\n{result.stdout[-600:]}{result.stderr[-300:]}",
        )
        (sarif,) = json.loads(report.read_text(encoding="utf-8-sig"))["runs"]
        rules = [r for r in sarif["tool"]["driver"]["rules"] if r["id"] in RULES]
        require(
            sorted(r["id"] for r in rules) == RULES
            and all(
                "executionTimeInSeconds" in r["properties"]
                and str(r["properties"].get("isEverSuppressed")).lower() != "true"
                for r in rules
            ),
            f"{path} missing or suppressed rule telemetry",
        )
        for invocation in sarif.get("invocations", []):
            for entry in invocation.get("ruleConfigurationOverrides", []):
                if entry["descriptor"]["id"] in RULES:
                    setting = entry["configuration"]
                    require(
                        setting.get("enabled", True)
                        and setting.get("level", "error") == "error",
                        f"{path} disabled or downgraded rule",
                    )
        findings = []
        for row in sarif["results"]:
            code = row["ruleId"]
            # The framework's Cores use no source generator, so none is accepted here.
            require(
                code != "FC012G",
                f"{path} generated code in Core {row['message']['text']}",
                "FC012G",
                "review",
            )
            if code in RULES:
                require(
                    not row.get("suppressions") and row["level"] == "error",
                    f"{path} suppressed or downgraded {code}",
                )
                loc = row["locations"][0]["physicalLocation"]
                source = Path(
                    unquote(urlparse(loc["artifactLocation"]["uri"]).path)
                ).relative_to(root)
                findings.append(
                    (
                        code,
                        f"{source}:{loc['region']['startLine']} {row['message']['text']}",
                    )
                )
            else:
                require(
                    row.get("level") != "error"
                    and not code.startswith("AD")
                    and code not in {"CS8032", "CS8034", "CS9057"},
                    f"{path} compiler failure {code}",
                )
        if findings:
            require(result.returncode != 0, f"{path} compiler accepted an error")
            raise Rejected(findings[0][0], " | ".join(d for _, d in findings), "block")
        require(
            result.returncode == 0 and evaluated.exists(),
            f"{path} incomplete build {result.stdout[-600:]}",
        )
        items = json.loads(evaluated.read_text(encoding="utf-8-sig"))["Items"]
        sources(root, path, spec, items)
        dll = root / "research/core/poc-core01/Analyzer/bin/Release/net11.0/Analyzer.dll"
        require(
            sum(Path(i["FullPath"]).resolve() == dll for i in items["Analyzer"]) == 1,
            f"{path} original analyzer absent from build",
        )
        # A BeforeTargets hook can add a binary after normal project evaluation.
        references = items["ReferencePathWithRefAssemblies"]
        require(references, f"{path} missing compiler references")
        foreign = sorted(
            r["Filename"]
            for r in references
            if r.get("FrameworkReferenceName") != "Microsoft.NETCore.App"
            or r.get("NuGetPackageId") != "Microsoft.NETCore.App.Ref"
        )
        require(
            not foreign,
            f"{path} non-platform compiler references {foreign}",
            "AR004",
            "block",
        )
        return RULES
