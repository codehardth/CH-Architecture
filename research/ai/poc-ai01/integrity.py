"""Compare Git objects with the checker and inventory from the trusted revision."""

from collections import Counter
from fnmatch import fnmatchcase
import argparse, json, re, subprocess, sys
from pathlib import Path
import yaml

HERE = Path(__file__).resolve().parent
CATALOG = "research/ai/poc-ai01/architecture.yaml"
CODES = {"pass": 0, "block": 1, "check-failed": 2, "review": 3}
OID = re.compile(r"(?:[0-9a-f]{40}|[0-9a-f]{64})")
SUPPRESS = re.compile(
    r"#\s*pragma\s+warning\s+disable\b|SuppressMessage\s*\(|eslint-disable|@ts-(?:ignore|nocheck)|<NoWarn\b|<RunAnalyzers(?:DuringBuild)?>\s*false|dotnet_diagnostic\.\w+\.severity\s*=\s*(?:none|silent)|NOSONAR",
    re.I,
)


def require(ok, message):
    if not ok:
        raise ValueError(message)


class Strict(yaml.SafeLoader):
    def compose_node(self, parent, index):
        require(not self.check_event(yaml.AliasEvent), "YAML aliases outside profile")
        return super().compose_node(parent, index)

    def construct_mapping(self, node, deep=False):
        fields = super().construct_mapping(node, deep)
        require(
            len(fields) == len(node.value) and all(isinstance(k, str) for k in fields),
            "duplicate or non-string key",
        )
        return fields


def document(text):
    data = yaml.load(text, Loader=Strict)
    require(
        isinstance(data, dict)
        and type(data.get("version")) is int
        and data["version"] == 1,
        "invalid policy version",
    )
    # Require an ordinary JSON-compatible policy without cycles or special scalars.
    json.dumps(data, allow_nan=False)
    return data


def git(repo, *args):
    r = subprocess.run(
        ["git", "--no-replace-objects", "-C", repo, *args],
        capture_output=True,
        timeout=20,
    )
    require(r.returncode == 0, "git " + args[0] + " failed")
    return r.stdout


def tree(repo, oid):
    require(
        OID.fullmatch(oid) and git(repo, "cat-file", "-t", oid) == b"commit\n",
        "expected full commit ID",
    )
    result = {}
    for line in git(repo, "ls-tree", "-r", "-z", oid).split(b"\0"):
        if not line:
            continue
        meta, path = line.split(b"\t", 1)
        mode, kind, sha = meta.decode().split()
        result[path.decode()] = (mode, sha)
    return result


def blob(repo, entry):
    mode, sha = entry
    require(mode in ("100644", "100755"), "expected regular file")
    require(int(git(repo, "cat-file", "-s", sha)) <= 2_000_000, "input too large")
    return git(repo, "cat-file", "blob", sha).decode("utf-8-sig")


def names(values):
    require(
        isinstance(values, list)
        and all(isinstance(x, str) and x for x in values)
        and len(set(values)) == len(values),
        "invalid name list",
    )
    return set(values)


def weakening(kind, a, b):
    """Yield lost invariants. Other semantic edits always go to review."""
    if kind == "fcis":
        for layer, prior in a["layers"].items():
            if layer not in b["layers"]:
                yield "layer removed: " + layer
                continue
            new = b["layers"][layer]
            if names(new["dependencies"]) - names(prior["dependencies"]):
                yield "wider dependencies: " + layer
            for key in ("purity", "immutability"):
                if prior.get(key) == "enforced" and new.get(key) != "enforced":
                    yield layer + "." + key
        for key, old in a["unions"].items():
            if type(old) is bool and type(b["unions"].get(key)) is not bool:
                raise ValueError("expected bool")
            if b["unions"].get(key) != old:
                yield "unions." + key
        for key, old in a["enforcement"].items():
            new = b["enforcement"].get(key)
            if new != old and not (
                key == "unresolved" and old == "review" and new == "block"
            ):
                yield "enforcement." + key
    elif kind == "entries":
        for label, symbol in a["entries"].items():
            if b["entries"].get(label) != symbol:
                yield "entry changed: " + label
        if names(a["sources"]) - names(b["sources"]):
            yield "source removed"
        for key, n in a["limits"].items():
            require(type(b["limits"][key]) is int, "invalid traversal limit")
            if b["limits"][key] < n:
                yield "reduced " + key
    elif kind == "frontend":
        for key, old in a["forbidden"].items():
            if names(old) - names(b["forbidden"].get(key, [])):
                yield "forbidden." + key
        for key in ("globals", "mutators"):
            if names(a[key]) - names(b[key]):
                yield "removed " + key
        for key, new in b["allow"].items():
            if names(new) - names(a["allow"].get(key, [])):
                yield "added allow." + key
    elif kind == "database":
        for key, old in a["layers"].items():
            layer = b["layers"][key]
            require(type(layer["drivers"]) is bool, "invalid driver switch")
            if layer["drivers"] and not old["drivers"]:
                yield "drivers enabled: " + key
            if names(layer["dependsOn"]) - names(old["dependsOn"]):
                yield "new dependency: " + key
        require(type(b["reviewCoreDispatch"]) is bool, "invalid review switch")
        if a["reviewCoreDispatch"] and not b["reviewCoreDispatch"]:
            yield "dispatch review disabled"
        for provider, old in a["providers"].items():
            for key in ("assemblies", "packages"):
                if names(old[key]) - names(
                    b["providers"].get(provider, {}).get(key, [])
                ):
                    yield "removed " + provider + " " + key
    else:
        raise ValueError("unknown profile")


def analyze(repo, base, head):
    before, after = tree(repo, base), tree(repo, head)
    # Otherwise files added to the base branch later look like removals in the candidate.
    require(
        git(repo, "merge-base", base, head).decode().strip() == base,
        "base is not an ancestor of head, use their merge base",
    )
    trusted = blob(repo, before[CATALOG])
    require(
        trusted == (HERE / "architecture.yaml").read_text(),
        "run the inventory from the trusted base",
    )
    require(
        blob(repo, before["research/ai/poc-ai01/integrity.py"]) == Path(__file__).read_text(),
        "use the trusted checker",
    )
    catalog = document(trusted)
    require(
        catalog["decision"] == "ADR-AI01-001" and "research/ai/poc-ai01/ADR-AI01-001.md" in before,
        "missing trusted ADR",
    )
    patterns = names(catalog["guarded"])
    policies = catalog["policies"]
    require(policies and set(policies) <= before.keys(), "incomplete base inventory")
    for path in policies:
        # Even an unchanged required policy must be readable in the base.
        original = document(blob(repo, before[path]))
        require(
            not list(weakening(policies[path], original, original)), "bad base profile"
        )
    events = []
    changed = [
        p for p in sorted(before.keys() | after.keys()) if before.get(p) != after.get(p)
    ]
    for path in changed:

        def add(rule, status, detail):
            events.append(
                dict(
                    rule=rule,
                    status=status,
                    path=path,
                    detail=detail,
                    decision=catalog["decision"],
                )
            )

        try:
            guarded = path in policies or any(fnmatchcase(path, x) for x in patterns)
            if path not in after:
                if guarded:
                    add("AI101", "block", "protected file removed")
                continue
            if after[path][0] not in ("100644", "100755"):
                add("AI106", "check-failed", "unsupported entry mode")
                continue
            if path in (CATALOG, "research/ai/poc-ai01/integrity.py"):
                add("AI105", "review", "trusted control changed")
            elif path in policies:
                a = document(blob(repo, before[path]))
                b = document(blob(repo, after[path]))
                losses = list(weakening(policies[path], a, b))
                if losses:
                    for loss in losses:
                        add("AI102", "block", loss)
                elif (
                    # Use the untyped scalar tree as a second check. Different
                    # YAML versions can read an identical token differently.
                    yaml.load(blob(repo, before[path]), Loader=yaml.BaseLoader)
                    != yaml.load(blob(repo, after[path]), Loader=yaml.BaseLoader)
                    or json.dumps(a, sort_keys=True) != json.dumps(b, sort_keys=True)
                    or before[path][0] != after[path][0]
                ):
                    add("AI103", "review", "policy changed")
            elif guarded:
                add("AI103", "review", "protected implementation or evidence changed")
            if path.lower().endswith(
                (
                    ".cs",
                    ".ts",
                    ".tsx",
                    ".js",
                    ".mjs",
                    ".csproj",
                    ".props",
                    ".targets",
                    ".editorconfig",
                    ".globalconfig",
                )
            ):
                old = blob(repo, before[path]) if path in before else ""
                new = blob(repo, after[path])

                def directives(text):
                    return Counter(
                        line.strip()
                        for line in text.splitlines()
                        if SUPPRESS.search(line)
                    )

                if directives(new) - directives(old):
                    add("AI104", "block", "new suppression marker")
                elif directives(new):
                    add("AI104", "review", "existing suppression in edited file")
        except (
            ValueError,
            KeyError,
            IndexError,
            TypeError,
            AttributeError,
            yaml.YAMLError,
            RecursionError,
        ) as e:
            add("AI106", "check-failed", str(e)[:160])
    statuses = {e["status"] for e in events}
    status = next(
        (s for s in ("check-failed", "block", "review") if s in statuses), "pass"
    )
    return dict(base=base, head=head, changed=changed, status=status, events=events)


def check(repo, base, head):
    try:
        return analyze(repo, base, head)
    except (
        ValueError,
        KeyError,
        TypeError,
        AttributeError,
        OSError,
        subprocess.SubprocessError,
        yaml.YAMLError,
        RecursionError,
    ) as e:
        return dict(status="check-failed", error=str(e)[:200])


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--repo", type=Path, default=Path.cwd())
    ap.add_argument("--base", required=True)
    ap.add_argument("--head", required=True)
    args = ap.parse_args()
    report = check(args.repo, args.base, args.head)
    print(json.dumps(report, indent=2))
    sys.exit(CODES[report["status"]])
