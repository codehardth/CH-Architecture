"""One YAML input, two derived Roslyn files. Reuse the POC-03 schema checks."""

from pathlib import Path, PurePosixPath
from importlib.util import module_from_spec, spec_from_file_location
import hashlib
import json
import re
import yaml

ROOT = Path(__file__).resolve().parent
loader = spec_from_file_location("poc03_policy", ROOT.parent / "poc-03/policy.py")
contracts = module_from_spec(loader)
loader.loader.exec_module(contracts)
UniqueLoader = contracts.UniqueLoader
ROLES = ("Core", "Infrastructure", "Shell")


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def keys(obj, expected):
    require(
        isinstance(obj, dict) and set(obj) == set(expected.split()),
        "Expected exactly " + expected,
    )


def parse(text):
    p = yaml.load(text, Loader=UniqueLoader)
    keys(p, "version architecture layers expectedUses unions effects enforcement")
    require(type(p["version"]) is int and p["version"] == 1, "Expected version 1")
    require(
        p["architecture"] == "functional-core-imperative-shell", "Unknown architecture"
    )
    layers = p["layers"]
    keys(layers, " ".join(ROLES))
    keys(p["expectedUses"], " ".join(ROLES))
    for name in ROLES:
        layer = layers[name]
        keys(
            layer,
            "project assembly namespace dependencies"
            + (" purity immutability" if name == "Core" else ""),
        )
        path = layer["project"]
        require(
            isinstance(path, str)
            and re.fullmatch(r"[A-Za-z0-9_./-]+\.csproj", path)
            and not path.startswith("/")
            and ".." not in PurePosixPath(path).parts
            and str(PurePosixPath(path)) == path,
            f"Bad project path for {name}",
        )
        for field in ("namespace", "assembly"):
            require(
                isinstance(layer[field], str)
                and re.fullmatch(r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+", layer[field]),
                f"Invalid {field} in {name}",
            )
        for refs in (layer["dependencies"], p["expectedUses"][name]):
            require(
                isinstance(refs, list)
                and all(t in ROLES and t != name for t in refs)
                and len(refs) == len(set(refs)),
                f"Invalid or duplicate edge from {name}",
            )
        require(
            set(p["expectedUses"][name]) <= set(layer["dependencies"]),
            f"Expected use contradicts permissions for {name}",
        )
    for field in ("assembly", "project", "namespace"):
        items = [layer[field].casefold() for layer in layers.values()]
        require(len(set(items)) == len(ROLES), f"Duplicate {field}")
        if field == "namespace":
            require(
                not any(a.startswith(b + ".") for a in items for b in items),
                "Overlapping namespaces",
            )
    core = layers["Core"]
    require(core["purity"] == "enforced", "FCIS requires the Core purity analyzer")
    require(
        core["immutability"] in ("enforced", "unchecked"),
        "Invalid immutability setting",
    )
    effects = p["effects"]
    keys(effects, "entryPoint union representation execution")
    require(effects["execution"] == "Shell", "Shell owns execution")
    for f in ("entryPoint", "union"):
        require(
            isinstance(effects[f], str)
            and effects[f].startswith(core["namespace"] + "."),
            "Effects must bind inside Core",
        )
    keys(p["enforcement"], "violation unresolved unmappedProject")
    g = p["enforcement"]
    require(
        g["violation"] == g["unmappedProject"] == "error"
        and g["unresolved"] in ("review", "block"),
        "Invalid enforcement policy",
    )
    # Union payload restrictions are independent of general reference permissions.
    data = contracts.parse(
        yaml.safe_dump(
            dict(
                version=1,
                coreAssembly=core["assembly"],
                entryPoint=effects["entryPoint"],
                effectUnion=effects["union"],
                unions=p["unions"],
                forbiddenNamespaces=[
                    layers[k]["namespace"] for k in ROLES if k != "Core"
                ]
                + ["System.IO", "System.Net"],
                forbiddenAssemblies=[
                    layers[k]["assembly"] for k in ROLES if k != "Core"
                ],
                effects=dict(
                    representation=effects["representation"], execution="shell"
                ),
            )
        )
    )
    mapping = dict(
        Layers={
            k: dict(
                Assembly=layers[k]["assembly"],
                Namespace=layers[k]["namespace"],
                Allowed=sorted(layers[k]["dependencies"]),
                Expected=sorted(p["expectedUses"][k]),
            )
            for k in ROLES
        },
        Immutable=core["immutability"] == "enforced",
    )
    return p, mapping, data


def encode(value):
    return json.dumps(value, sort_keys=True, indent=2, ensure_ascii=False) + "\n"


def project(parsed, directory):
    _, layers, contract = parsed
    left, right = encode(layers), encode(contract)
    (directory / "layers.json").write_bytes(left.encode())
    (directory / "architecture.json").write_bytes(right.encode())
    return hashlib.sha256((left + "\n" + right).encode()).hexdigest()
