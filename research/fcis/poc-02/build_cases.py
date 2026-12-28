"""Small, explicit projection of ONE layer matrix. C# fixtures and model facts are independent."""

from pathlib import Path
import json
import yaml

ROOT = Path(__file__).resolve().parent
LAYERS = ("Core", "Storage", "Shell")


def dump(obj):
    return json.dumps(obj, indent=2, ensure_ascii=False) + "\n"


def y(obj):
    return yaml.safe_dump(obj, sort_keys=False)


def compile_policy(spec):
    if (
        set(spec) != {"name", "version", "layers"}
        or spec["version"] != 1
        or spec["name"] != "Shop"
    ):
        raise ValueError("Expected Shop v1")
    if set(spec["layers"]) != set(LAYERS):
        raise ValueError("This pilot has three fixture layers")
    # Keep the CALM prefixItems and generated node inventory in the same order.
    layers = {layer: spec["layers"][layer] for layer in LAYERS}
    for src, dests in layers.items():
        if (
            not isinstance(dests, list)
            or len(set(dests)) != len(dests)
            or set(dests) - set(layers)
            or src in dests
        ):
            raise ValueError(src)
    banned = {
        s: [t for t in layers if t != s and t not in allow]
        for s, allow in layers.items()
    }
    guardian = dict(
        version=1,
        modules=[dict(id="Shop", projects=["src/**/*.csproj"])],
        layers=[
            dict(id=s, projects=[f"src/Shop.{s}/*.csproj"], allowedDependencies=ds)
            for s, ds in layers.items()
        ],
        rules={"AG002": "warning"},
        gate={"failOn": "warning"},
    )
    linter = dict(
        version=2,
        name="Shop architecture",
        layers={s.lower(): dict(namespace="Shop." + s) for s in layers},
        analysis=dict(
            target_assemblies=["Shop." + s for s in layers],
            assembly_search_paths=["artifacts"],
            configuration="Release",
            coverage="error",
        ),
        contracts=dict(
            strict=[
                dict(
                    id="deny-" + s.lower(),
                    name="deny-" + s.lower(),
                    source=s.lower(),
                    forbidden=[t.lower() for t in ts],
                    reason="Dependencies must follow Shop layer policy.",
                )
                for s, ts in banned.items()
                if ts
            ],
            strict_assembly_dependency=[
                dict(
                    id="assembly-" + s.lower(),
                    name="assembly-" + s.lower(),
                    source="Shop." + s,
                    forbidden=["Shop." + t for t in ts],
                    reason="Enforce direct assembly references.",
                )
                for s, ts in banned.items()
                if ts
            ],
            strict_coverage=[
                dict(
                    id="mapped",
                    name="mapped",
                    scope="namespace",
                    roots=[dict(namespace="Shop")],
                    reason="Every Shop namespace must have an owner.",
                )
            ],
        ),
    )
    au = {"Shop." + s: ["Shop." + t for t in ts] for s, ts in banned.items()}
    ids = [s.lower() for s in layers]
    edges = []
    for s, ts in layers.items():
        for t in ts:
            edges.append({"connects": connect(s, t)})
    if not edges:
        raise ValueError("Pilot requires at least one allowed edge")
    pattern = {
        "$schema": SCHEMA,
        "$id": "https://example.org/shop-pattern.json",
        "title": "Shop dependencies",
        "type": "object",
        "properties": {
            "nodes": {
                "type": "array",
                "minItems": len(ids),
                "maxItems": len(ids),
                "prefixItems": [
                    {
                        "$ref": CORE + "#/defs/node",
                        "properties": {"unique-id": {"const": i}},
                    }
                    for i in ids
                ],
            },
            "relationships": {
                "type": "array",
                "items": {
                    "allOf": [
                        {"$ref": CORE + "#/defs/relationship"},
                        {
                            "type": "object",
                            "properties": {"relationship-type": {"enum": edges}},
                        },
                    ]
                },
            },
        },
        "required": ["nodes", "relationships"],
    }
    return {
        "architecture.guardian.yaml": y(guardian),
        "linter.yml": y(linter),
        "archunit.json": dump(au),
        "pattern.json": dump(pattern),
    }


SCHEMA = "https://calm.finos.org/release/1.2/meta/calm.json"
CORE = SCHEMA.replace("calm.json", "core.json")


def connect(s, t):
    return {"source": {"node": s.lower()}, "destination": {"node": t.lower()}}


def fixture(path, case, policies):
    if case["mode"] not in {
        "call",
        "alias",
        "signature",
        "generic",
        "typeof",
        "unmapped",
        "unused",
        "clock",
        "mutation",
    }:
        raise ValueError(case["mode"])
    for field in ("code", "model"):
        src, dst = case[field].split(">")
        if src == dst or src not in LAYERS or dst not in LAYERS:
            raise ValueError(case[field])
    path.mkdir(parents=True, exist_ok=True)
    for name, content in policies.items():
        (path / name).write_text(content)
    mode = case["mode"]
    (path / "Directory.Build.props").write_text((ROOT / "Fixture.props").read_text())
    layers = list(LAYERS) + (["Orphan"] if mode == "unmapped" else [])
    if mode == "unmapped":
        inv = yaml.safe_load((path / "linter.yml").read_text())
        inv["analysis"]["target_assemblies"].append("Shop.Orphan")
        (path / "linter.yml").write_text(y(inv))
    ms, mt = case["model"].split(">")
    nodes = [
        {
            "unique-id": n.lower(),
            "node-type": "service",
            "name": "Shop." + n,
            "description": "Logical layer " + n,
        }
        for n in layers
    ]
    model = {
        "$schema": SCHEMA,
        "nodes": nodes,
        "relationships": [
            {
                "unique-id": "edge",
                "relationship-type": {"connects": connect(ms, mt)},
                "description": "Declared dependency",
            }
        ],
    }
    (path / "architecture.json").write_text(dump(model))
    s, t = case["code"].split(">")
    xml = ""
    for n in layers:
        directory = path / "src" / ("Shop." + n)
        directory.mkdir(parents=True, exist_ok=True)
        xml += f'  <Project Path="src/Shop.{n}/Shop.{n}.csproj" />\n'
        ref = (
            f'<ItemGroup><ProjectReference Include="../Shop.{t}/Shop.{t}.csproj" /></ItemGroup>'
            if n == s
            else ""
        )
        (directory / f"Shop.{n}.csproj").write_text(
            f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><NuGetAudit>false</NuGetAudit><UseSharedCompilation>false</UseSharedCompilation></PropertyGroup>{ref}</Project>\n'
        )
        statement = ""
        prefix = ""
        if s == n:
            typ = f"Shop.{t}.Port"
            if mode == "alias":
                prefix = f"using Other = {typ};\n"
            statement = {
                "signature": f"public static {typ} Echo({typ} x) => x;",
                "generic": f"public static System.Collections.Generic.List<{typ}> Items() => new();",
                "typeof": f"public static System.Type Kind() => typeof({typ});",
                "alias": "public static int Call() => Other.Get();",
                "unused": "public static int Call() => 1;",
            }.get(mode, f"public static int Call() => {typ}.Get();")
        if n == "Core":
            statement += {
                "clock": "public static System.DateTime Read() => System.DateTime.UtcNow;",
                "mutation": "public static void Change(int[] x) => x[0]++;",
            }.get(mode, "")
        (directory / "Port.cs").write_text(
            prefix
            + f"namespace Shop.{n};\npublic sealed class Port\n{{\n    public static int Get() => 1;\n    {statement}\n}}\n"
        )
    (path / "Shop.slnx").write_text("<Solution>\n" + xml + "</Solution>\n")


def load(name):
    return yaml.safe_load((ROOT / name).read_text())
