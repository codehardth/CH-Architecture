"""Translate a small closed YAML schema into Roslyn AdditionalFiles input."""

import json
import re
import sys
from pathlib import Path

import yaml


class UniqueLoader(yaml.SafeLoader):
    def construct_mapping(self, node, deep=False):
        result = super().construct_mapping(node, deep)
        if len(result) != len(node.value):
            raise ValueError("Duplicate mapping key")
        return result


def parse(text):
    spec = yaml.load(text, Loader=UniqueLoader)

    def keys(obj, names):
        if not isinstance(obj, dict) or set(obj) != set(names.split()):
            raise ValueError("Expected exactly " + names)

    def name(value):
        if type(value) is not str or not re.fullmatch(
            r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+", value
        ):
            raise ValueError(f"Expected a qualified name, got {value!r}")
        return value

    keys(
        spec,
        "version coreAssembly entryPoint effectUnion forbiddenNamespaces forbiddenAssemblies unions effects",
    )
    if type(spec["version"]) is not int or spec["version"] != 1:
        raise ValueError("Expected version 1")
    for k in ("coreAssembly", "entryPoint", "effectUnion"):
        name(spec[k])
    for k in ("forbiddenNamespaces", "forbiddenAssemblies"):
        values = spec[k]
        if (
            not isinstance(values, list)
            or not values
            or len({name(v) for v in values}) != len(values)
        ):
            raise ValueError(f"Expected distinct names in {k}")
    u = spec["unions"]
    keys(
        u,
        "exhaustiveMatching allowDiscardPattern allowInfrastructureCases allowMutableState",
    )
    if u["exhaustiveMatching"] not in ("required", "optional"):
        raise ValueError("Unknown matching policy")
    for k in ("allowDiscardPattern", "allowInfrastructureCases", "allowMutableState"):
        if type(u[k]) is not bool:
            raise ValueError(f"Expected a boolean in {k}")
    e = spec["effects"]
    keys(e, "representation execution")
    if e["representation"] not in ("data", "unchecked") or e["execution"] != "shell":
        raise ValueError("Only shell execution is supported")
    return dict(
        Core=spec["coreAssembly"],
        Entry=spec["entryPoint"],
        Effect=spec["effectUnion"],
        Namespaces=spec["forbiddenNamespaces"],
        Assemblies=spec["forbiddenAssemblies"],
        Exhaustive=u["exhaustiveMatching"] == "required",
        NoFallback=not u["allowDiscardPattern"],
        NoInfrastructure=not u["allowInfrastructureCases"],
        Immutable=not u["allowMutableState"],
        Data=e["representation"] == "data",
    )


if __name__ == "__main__":
    target = Path(sys.argv[2])
    policy = parse(Path(sys.argv[1]).read_text())
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(json.dumps(policy, indent=2) + "\n")
