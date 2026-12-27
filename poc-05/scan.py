"""Index trusted C# projects and explain the effects reachable from selected methods."""

from __future__ import annotations
import argparse
from collections import defaultdict, deque
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from urllib.parse import quote

import yaml

ROOT = Path(__file__).resolve().parent
SDK = "11.0.101"
ENGINE = ROOT / "Engine/bin/Release/net11.0/Trace.dll"
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
ENV = dict(
    os.environ,
    DOTNET_CLI_TELEMETRY_OPTOUT="1",
    DOTNET_NOLOGO="1",
    MSBUILDUSESERVER="0",
    DOTNET_CLI_USE_MSBUILD_SERVER="0",
    DOTNET_CLI_UI_LANGUAGE="en-US",
    DOTNET_PROCESSOR_COUNT="3",
)


class Unique(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        result = super().construct_mapping(node, deep)
        if len(result) != len(node.value):
            raise ValueError("Duplicate YAML key")
        return result


def encode(obj):
    return json.dumps(obj, indent=2, ensure_ascii=False, sort_keys=True) + "\n"


def load(path):
    return yaml.load(path.read_text(), Loader=Unique)


def parse(path):
    p = load(path)
    if (
        not isinstance(p, dict)
        or set(p) != set("version root project sources opaque limits entries".split())
        or type(p["version"]) is not int
        or p["version"] != 1
    ):
        raise ValueError("Expected POC-05 policy v1")
    root = (path.parent / p["root"]).resolve()
    project = (root / p["project"]).resolve()
    if (
        not project.is_relative_to(root)
        or not project.is_file()
        or project.suffix != ".csproj"
    ):
        raise ValueError("Missing root project or path outside inventory")
    for field in ["sources", "opaque"]:
        if not isinstance(p[field], list) or not all(
            isinstance(n, str) and n for n in p[field]
        ):
            raise ValueError("Expected assembly names")
    names = p["sources"] + p["opaque"]
    if not p["sources"] or len(set(names)) != len(names):
        raise ValueError("Declare each assembly exactly once")
    if (
        not isinstance(p["entries"], dict)
        or not p["entries"]
        or not all(
            isinstance(k, str) and k.strip() and isinstance(v, str) and v.strip()
            for k, v in p["entries"].items()
        )
    ):
        raise ValueError("Expected named entry points")
    if (
        not isinstance(p["limits"], dict)
        or set(p["limits"]) != {"maxDepth", "maxMethods"}
        or any(type(n) is not int or n < 1 for n in p["limits"].values())
    ):
        raise ValueError("Supply positive traversal limits")
    return p, root, project


def dotnet(*args):
    res = subprocess.run(
        ["dotnet", *map(str, args)],
        cwd=ROOT,
        env=ENV,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        timeout=180,
    )
    if res.returncode:
        raise RuntimeError(res.stdout[-2000:])
    return res.stdout.strip()


def prepare():
    if dotnet("--version") != SDK:
        raise RuntimeError(f"Expected SDK {SDK}")
    dotnet("build", "Engine", "-m:1", "-c", "Release")


def capture(project, folder):
    folder.mkdir(exist_ok=False, parents=True)
    log = dotnet(
        "build",
        project,
        "-m:1",
        "-c",
        "Release",
        "--no-incremental",
        "-p:UseSharedCompilation=false",
        "-p:ProvideCommandLineArgs=true",
        f"-p:CHCaptureDir={folder}",
        f'-p:CustomAfterMicrosoftCommonTargets={ROOT/"Engine/Capture.targets"}',
    )
    (folder / "build.log").write_text(log)
    return folder


def index(folder, root, sources, opaque, work):
    work.mkdir(parents=True, exist_ok=False)
    inp = work / "input.json"
    inp.write_text(
        encode(
            dict(Root=str(root), Capture=str(folder), Sources=sources, Opaque=opaque)
        )
    )
    output = work / "graph.json"
    dotnet(ENGINE, inp, output)
    return json.loads(output.read_text())


def decide(findings):
    if any(item["id"] == "FC012" for item in findings):
        return "block"
    return "review" if findings else "pass"


class Graph:
    def __init__(self, raw):
        self.nodes = set(raw["nodes"])
        self.edges = defaultdict(list)
        self.findings = defaultdict(list)
        for link in raw["calls"]:
            if not {link["from"], link["to"]} <= self.nodes:
                raise ValueError(f"Dangling edge {link}")
            self.edges[link["from"]].append(link)
        for item in raw["findings"]:
            self.findings[item["owner"]].append(item)

    def trace(self, entry, maxDepth, maxMethods):
        if entry not in self.nodes:
            raise ValueError(f"Missing entry: {entry}")
        direct = [d for d in self.findings[entry] if d["direct"]]
        pending = deque([entry])
        paths = {entry: []}
        issues = []
        while pending:
            node = pending.popleft()
            path = paths[node]
            for d in self.findings[node]:
                if not d["resolved"]:
                    issues.append(dict(d, path=path))
            for edge in self.edges[node]:
                target = edge["to"]
                if target in paths:
                    continue
                if len(path) >= maxDepth or len(paths) >= maxMethods:
                    reason = "maxDepth" if len(path) >= maxDepth else "maxMethods"
                    issues.append(
                        dict(
                            id="FC012U",
                            owner=node,
                            site=edge["site"],
                            detail=f"{reason} reached before {target}",
                            path=path,
                            direct=False,
                            resolved=False,
                        )
                    )
                    continue
                paths[target] = path + [edge]
                pending.append(target)
        issues.sort(
            key=lambda d: (
                d["id"],
                len(d["path"]),
                d["owner"],
                d["site"]["line"],
                d["site"]["column"],
                d["detail"],
            )
        )
        return dict(
            entry=entry,
            entryOnly=decide(direct),
            status=decide(issues),
            visited=list(paths),
            issues=issues,
        )

    def analyze(self, entries, limits):
        results = {name: self.trace(node, **limits) for name, node in entries.items()}
        status = decide([d for r in results.values() for d in r["issues"]])
        return dict(status=status, entries=results)


def scan(path, work):
    config, root, project = parse(path)
    prepare()
    folder = capture(project, work / "build")
    raw = index(folder, root, config["sources"], config["opaque"], work / "source")
    return Graph(raw).analyze(config["entries"], config["limits"])


def sarif(entries):
    """Keep the entry call site as the primary location and the terminal as the last step."""

    def location(site, text):
        return {
            "physicalLocation": {
                "artifactLocation": {"uri": quote(site["file"])},
                "region": {"startLine": site["line"], "startColumn": site["column"]},
            },
            "message": {"text": text},
        }

    results = []
    for name, row in entries.items():
        for issue in row["issues"]:
            points = [
                location(e["site"], f'{e["from"]} → {e["to"]}') for e in issue["path"]
            ]
            points.append(location(issue["site"], issue["detail"]))
            flow = {"locations": [{"location": point} for point in points]}
            results.append(
                {
                    "ruleId": issue["id"],
                    "level": "error" if issue["id"] == "FC012" else "warning",
                    "message": {
                        "text": f'{name} reaches {issue["owner"]}. {issue["detail"]}'
                    },
                    "locations": [points[0]],
                    "codeFlows": [{"threadFlows": [flow]}],
                }
            )
    return {
        "version": "2.1.0",
        "runs": [
            {"tool": {"driver": {"name": "CH-Architecture POC-05"}}, "results": results}
        ],
    }


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--policy", type=Path, default=ROOT / "architecture.yaml")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    base = ROOT / ".work"
    base.mkdir(exist_ok=True)
    work = Path(tempfile.mkdtemp(dir=base, prefix="scan-"))
    try:
        result = scan(args.policy.resolve(), work)
    except (
        RuntimeError,
        ValueError,
        TypeError,
        KeyError,
        OSError,
        yaml.YAMLError,
        subprocess.SubprocessError,
    ) as exc:
        result = dict(status="check-failed", message=str(exc))
    (work / "report.json").write_text(encode(result))
    if "entries" in result:
        (work / "report.sarif").write_text(encode(sarif(result["entries"])))
    if args.json:
        print(encode(result), end="")
    else:
        for key, row in result.get("entries", {}).items():
            print(key, row["status"])
            for d in row["issues"]:
                names = [edge["from"] for edge in d["path"]] + [d["owner"]]
                print(" ", d["id"], " -> ".join(names), d["detail"], d["site"])
        print(result["status"].upper(), result.get("message", ""), work / "report.json")
    return CODES[result["status"]]


if __name__ == "__main__":
    sys.exit(main())
