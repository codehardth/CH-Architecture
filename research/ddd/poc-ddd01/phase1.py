"""Independent expectations for the Phase 1 discovery and mutation experiments."""
from pathlib import Path
import json
import shutil
import subprocess
import tempfile

from verify import DLL, HERE, require, scan

GRAPH = HERE.parent / "poc-ddd06c/fixtures"
CONFIG = (HERE.parent / "poc-ddd06b/fixtures/architecture.yaml").read_text()
FCIS = HERE.parents[1] / "fcis"


def entities(report):
    rows = report["entities"]
    result = {r["type"].split(".")[-1]: r for r in rows}
    require(len(rows) == len(result), "unexpected duplicate in fixtures")
    require([r["score"] for r in rows] == sorted((r["score"] for r in rows), reverse=True), "rank")
    return result


def roots(report, status):
    return {k for k, v in entities(report).items() if v["rootStatus"] == status}


def labels(report):
    truth = json.loads((FCIS / "poc-14e/labels.json").read_text())
    rows = entities(report)
    positives, controls = set(truth["entities"]), set(truth["nonEntities"])
    require(positives.isdisjoint(controls) and positives | controls <= rows.keys(), "label mismatch")
    candidates = {name for name, row in rows.items() if row["classification"] == "EntityCandidate"}
    require(not (positives - candidates), ("missed", positives - candidates))
    require(not (controls & candidates), ("incorrect", controls & candidates))
    require(rows["Address"]["classification"] == "ValueObject", "explicit value object")
    require(rows["View"]["classification"] == "Uncertain", "identity only")
    require(rows["Mapped"]["score"] == 3 and rows["Shipment"]["score"] == 3, "ORM signals")
    require(rows["Cart"]["score"] == 5, "inherited identity and entity marker")
    return len(positives), len(controls)


def writes(report, approved):
    lines = (GRAPH / "Models/Changes.cs").read_text().splitlines()
    marked = {i: line.split("// ")[1] for i, line in enumerate(lines, 1) if "// " in line}
    cases = {marked[w["write"]["line"]]: w for w in report["mutations"]
             if w["write"]["file"] == "Models/Changes.cs" and w["write"]["line"] in marked}
    require(len(cases) == len(marked) == 13, "missing write")
    require(all(c["strict"] == "FC012" for c in cases.values()), "strict drift")
    allowed = {"inherited-field", "inherited-auto", "direct", "mixed"} if approved else set()
    require({k for k, v in cases.items() if v["proposed"] == "FC012M"} == allowed, cases)
    for key in ("inherited-field", "inherited-auto"):
        w = cases[key]["write"]
        require(w["inherited"] and w["declaringType"] == "Models/Shop.Parent" and
                w["receiver"] == "Models/Shop.Child", w)
    require(cases["custom"]["write"]["storage"] == "custom-setter", "setter body")
    for key in ("other", "nested", "local-alias"):
        require(cases[key]["write"]["storage"] == "other-receiver", key)


def extra_controls(root):
    source = root / "Models/Controls.cs"
    policy = root / "architecture.yaml"
    policy.write_text("purity: {profile: pragmatic, entities: [Shop.Counter]}\n")
    source.write_text("""namespace Shop;
public abstract class CounterBase {
    protected int Custom { get => field + 1; set; }
    protected int Plain { get; set; }
}
public sealed class Counter : CounterBase {
    public void Change() {
        Custom++;
        base.Custom += 2;
        Plain++;
    }
}
public class StaticKey {
    [System.ComponentModel.DataAnnotations.Key] public static int Key { get; set; }
}
""")
    result = scan(root)
    changes = [(m["write"]["storage"], m["proposed"]) for m in result["mutations"]
               if m["write"]["file"] == "Models/Controls.cs"]
    require(changes == [("custom-getter", "FC012"), ("custom-getter", "FC012"),
                        ("auto-property", "FC012M")], changes)
    require(entities(result)["StaticKey"]["classification"] == "Uncertain", "static key")
    # The discovery host uses these assemblies. The input project does not reference them.
    for dependency in ("YamlDotNet.Core.IParser", "Discovery.Fact"):
        source.write_text("public class Missing { public " + dependency + " Value; }")
        scan(root, invalid=True)
    source.unlink()
    policy.unlink()


def verify():
    original = scan(GRAPH)
    require(not original["markers"], "unexpected configuration")
    require(roots(original, "Candidate") == {"NoIdentity", "Standard", "Ticket", "Order"}, "conventions")
    require(roots(original, "Inferred") == {"Ledger"}, "lifecycle fallback")
    require(not {"Middle<T>", "AggregateRoot", "AggregateRoot<T>"} & entities(original).keys(), "abstract type")
    positive, negative = labels(original)
    writes(original, False)
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory) / "trial"
        shutil.copytree(GRAPH, root)
        policy = root / "architecture.yaml"
        extra_controls(root)

        def run(text, invalid=False):
            policy.write_text(text)
            report = scan(root, invalid)
            require(policy.read_text() == text, "policy modified")
            return report

        declared = run(CONFIG)
        require(roots(declared, "Declared") == {"Generic", "Order", "Custom", "Indirect", "Ticket", "Derived"},
                "incorrect declaration")
        entries = {r["entry"]["type"]: r for r in declared["markers"]}
        require(entries["Domain.IShared"]["status"] == "ambiguous" and
                entries["Domain.IShared"]["matches"] == ["Contracts/Domain.IShared", "Other/Domain.IShared"],
                "ambiguous marker")
        require(entries["Domain.IMissing"]["status"] == "missing", "missing marker")
        require(all(r["entry"]["line"] > 0 for r in declared["markers"]), "configuration locations")
        rows = entities(declared)
        require({"identity", "transition", "store", "convention", "declared"} <=
                {f["kind"] for f in rows["Order"]["evidence"]}, "lost evidence")
        require({f["target"] for f in rows["Ticket"]["evidence"] if f["kind"] == "declared"} ==
                {"Contracts/Domain.ICustom", "Contracts/Domain.AggregateRoot<T>"}, "indirect marker")
        require(all(f["file"] == "Contracts/Contracts.cs" and f["line"] > 0
                    for f in rows["Ticket"]["evidence"] if f["kind"] == "declared"), "marker location")
        require(rows["Foreign"]["rootStatus"] == rows["WrongArity"]["rootStatus"] == "Uncertain", "false match")
        writes(declared, False)
        require(not any(m["approved"] for m in declared["mutations"]), "marker approved a write")

        qualified = CONFIG.replace("- Domain.IShared", "- {type: Domain.IShared, assembly: Other}")
        selected = run(qualified + "\npurity: {profile: pragmatic, entities: [Shop.Child]}\n")
        require(roots(selected, "Declared") == roots(declared, "Declared") | {"Shadow"}, "qualified marker")
        writes(selected, True)
        require(selected["approvedTypes"] == ["Models/Shop.Child"], "approval mismatch")
        wrong_project = run("project: Other/Other.csproj\npurity: {profile: pragmatic, entities: [Shop.Child]}\n")
        writes(wrong_project, False)
        require(wrong_project["unresolvedApprovals"] == ["Shop.Child"], "wrong project approval")
        base = run("purity: {profile: pragmatic, entities: [Shop.Parent, Shop.Unknown]}\n")
        writes(base, False)
        require(base["unresolvedApprovals"] == ["Shop.Unknown"], "unknown approval")
        distinct = run("ddd: {aggregateRoots: {baseClasses: [Domain.AggregateRoot, 'Domain.AggregateRoot<,>']}}")
        require(roots(distinct, "Declared") == {"Standard", "WrongArity"}, "arity mismatch")
        require("Order" in roots(distinct, "Candidate"), "generic matched non-generic marker")
        # Lifecycle evidence and conventions survive missing configuration, including an
        # unresolved assembly. A declaration alone grants no mutation exception.
        missing = run("ddd: {aggregateRoots: {baseClasses: [{type: Domain.AggregateRoot<>, assembly: Absent}]}}")
        require(missing["markers"][0]["status"] == "missing", "missing assembly")
        require(entities(missing) == entities(original), "lost existing evidence")
        policy.unlink()
        require(scan(root) == original, "output changed after removal")
        for bad in ["interfaces: Domain.IShared", "baseClasses: [AggregateRoot]",
                    "interfaces: [{type: Domain.ICustom}]", "interfaces: [Domain.ICustom, Domain.ICustom]",
                    "interfaces: [Domain.IRoot<int>]", "interface: []"]:
            run("ddd:\n  aggregateRoots:\n    " + bad, invalid=True)
        run("ddd: {aggregateRoots: {interfaces: [], interfaces: []}}", invalid=True)
        run("purity: {profile: pragmatic, entities: ['*']}", invalid=True)
        # The CLI also supports an explicitly selected file outside the source graph.
        supplied = Path(directory) / "external.yaml"
        supplied.write_text(CONFIG)
        external = subprocess.run(["dotnet", DLL, root, "--policy", supplied], check=True,
                                  capture_output=True, text=True, timeout=90)
        require(json.loads(external.stdout) == declared, "policy selection")
        # Resolve a marker two references away by its literal assembly name.
        contracts = root / "Contracts/Contracts.csproj"
        contracts.write_text(contracts.read_text().replace(
            "</PropertyGroup>", "<AssemblyName>Domain.Core</AssemblyName></PropertyGroup>"))
        models = root / "Models/Models.csproj"
        bridge = root / "Bridge"
        bridge.mkdir()
        (bridge / "Bridge.csproj").write_text(models.read_text())
        (bridge / "Base.cs").write_text("namespace Shop; public abstract class Via<T> : Domain.Middle<T> { }")
        models.write_text(models.read_text().replace("Contracts/Contracts", "Bridge/Bridge"))
        source = root / "Models/Models.cs"
        source.write_text(source.read_text().replace("Middle<Guid>", "Via<Guid>"))
        renamed = run(CONFIG.replace("assembly: Contracts", "assembly: Domain.Core"))
        require({f["target"] for f in entities(renamed)["Ticket"]["evidence"] if f["kind"] == "declared"} ==
                {"Domain.Core/Domain.ICustom", "Domain.Core/Domain.AggregateRoot<T>"}, "transitive marker")
        require("Order" not in roots(run(CONFIG), "Declared"), "used project filename for renamed assembly")
        contracts.write_text(contracts.read_text().replace("Domain.Core", "Other"))
        scan(root, invalid=True)
    print(f"{positive} entity labels, {negative} controls, 13 writes and marker resolution checks passed")


if __name__ == "__main__":
    verify()
