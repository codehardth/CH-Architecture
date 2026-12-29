"""Independent controls for ownership, root conflicts and approved boundary checks."""
from copy import deepcopy
from hashlib import sha256
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from verify import DLL, HERE, require

CASES = HERE.parent / "poc-ddd07"
MODEL = json.loads((CASES / "reviewed.json").read_bytes())
ORDER, LINE, INVOICE = ("Domain/Sales." + name for name in ("Order", "Line", "Invoice"))


def review(report, name):
    return next(r for r in report["rootReviews"] if r["type"] == name)


def edge(report):
    return next(e for e in report["ownership"] if e["link"]["owner"] == ORDER)


def evidence(report):
    return {e["kind"] for e in edge(report)["evidence"]}


def verify(tmp):
    source = tmp / "source"
    shutil.copytree(CASES / "fixtures", source)
    order = source / "Domain/Order.cs"
    original = order.read_text()
    application = source / "App/Checkout.cs"
    checkout = application.read_text()
    mapping = source / "Domain/Order.hbm.xml"
    config = tmp / "review.json"

    def scan(model=None, markers=True, invalid=False):
        args = ["dotnet", DLL, source]
        if markers:
            args.extend(["--policy", CASES / "markers.yaml"])
        if model is not None:
            config.write_text(json.dumps(model))
            args.extend(["--model", config])
        result = subprocess.run(args, text=True, capture_output=True, timeout=90)
        if invalid:
            require(result.returncode == 2 and not result.stdout and result.stderr.strip(), result.stderr)
            return
        require(result.returncode == 0, result.stderr)
        data = json.loads(result.stdout)
        require(data["mode"] == "review-only" and not data["approvedTypes"], "implicit purity approval")
        require(not any(m["proposed"] != "FC012" for m in data["mutations"]), "purity change")
        for row in data["ownership"]:
            for site in row["evidence"]:
                lines = (source / site["file"]).read_text().splitlines()
                require(0 < site["line"] <= len(lines) and 0 < site["column"] <= len(lines[site["line"] - 1]),
                        "invalid source location")
        return data

    zero = scan(markers=False)
    require(review(zero, ORDER)["status"] == "Candidate", "missing convention")
    require(edge(zero)["role"] == "Child" and edge(zero)["persistence"] == "Unknown", "unverified cascade")
    require({"allocated", "created", "factory", "added", "root-contract", "root-save", "read-only-view",
             "live-list", "child-reference", "snapshot"} <= evidence(zero), "incomplete ownership path")
    require(set(b["decision"] for b in zero["boundaries"]) == {"Review", "Unrestricted"}, "automatic approval")
    declared = scan()
    root = review(declared, ORDER)
    require(root["status"] == "Declared" and review(declared, INVOICE)["status"] == "Declared", "declarations")
    require({"identity", "transition", "convention", "declared", "owns", "store", "persist"} <=
            {s["kind"] for s in root["evidence"]}, "lost lifecycle")
    require(declared["boundaries"] == zero["boundaries"], "marker changed enforcement")
    confirmed = scan(MODEL)
    require(edge(confirmed)["persistence"] == "Cascade" and "mapping" in evidence(confirmed), "missing cascade")
    require(confirmed["mutations"] == declared["mutations"], "confirmation changed purity")
    labels = {}
    for b in confirmed["boundaries"]:
        site = b["site"]
        line = (source / site["file"]).read_text().splitlines()[site["line"] - 1]
        label = "reference" if site["kind"] == "reference" else line.split("// ")[-1]
        require(label not in labels, "duplicated finding")
        labels[label] = (b["decision"], b["reason"])
    expected = {
        "add": ("Allowed", "through-root"), "through-root": ("Allowed", "through-root"),
        "detached": ("Allowed", "detached-container"),
        "reference": ("Violation", "restricted-reference"),
        **{key: ("Violation", "leaked-child") for key in ("call", "increment", "wrapper-element", "copied-reference")},
        **{key: ("Violation", "leaked-collection") for key in ("clear", "alias")}
    }
    require(labels == expected, labels)
    require(scan(MODEL) == confirmed, "nondeterministic result")
    open_model = dict(MODEL, forbiddenReferences=[], mappings=[])
    unrestricted = scan(open_model)
    require(edge(unrestricted)["persistence"] == "Unknown" and "root-save" in evidence(unrestricted), "save alone")
    require([b["decision"] for b in unrestricted["boundaries"] if b["site"]["kind"] == "reference"] ==
            ["Unrestricted"], "undeclared restriction")
    application.write_text(checkout.replace("repo.Save(order);", ""))
    require(edge(scan(MODEL))["persistence"] == "Unknown", "mapping alone")
    application.write_text(checkout.replace("repo.Save(order);", "repo.Save(default(Order));"))
    null_save = scan(MODEL)
    require("root-save" not in evidence(null_save) and edge(null_save)["persistence"] == "Unknown",
            "null argument counted as a root save")
    application.write_text(checkout)

    xml = mapping.read_bytes()
    for changed_xml in (xml.replace(b'cascade="all-delete-orphan"', b'cascade="none"'),
                        xml.replace(b'name="lines"', b'name="other"')):
        mapping.write_bytes(changed_xml)
        scan(MODEL, invalid=True)
        changed = deepcopy(MODEL)
        changed["mappings"][0]["sha256"] = sha256(mapping.read_bytes()).hexdigest()
        require(edge(scan(changed))["persistence"] == "Unknown", "unrelated mapping")
    mapping.write_bytes(xml)
    order.write_text(original + "\npublic interface ILines { void Save(Line item); }")
    collision = scan(MODEL)
    require(review(collision, LINE)["status"] == "Conflict" and "child-contract" in evidence(collision),
            "standalone persistence")
    require(next(a for a in collision["aggregates"] if a["type"] == LINE)["status"] == "conflict",
            "legacy child conflict")
    require(edge(collision)["persistence"] == "Unknown", "conflicted persistence")
    application.write_text(checkout.replace("IOrders repo", "IOrders repo, ILines children")
                           .replace("repo.Save(order);", "repo.Save(order); children.Save(order.First);"))
    require("child-save" in evidence(scan(MODEL)), "independent child save call")
    application.write_text(checkout)
    order.write_text(original.replace("class Line\n", "class Line : IAggregateRoot\n"))
    conflict = scan(MODEL)
    child = review(conflict, LINE)
    require(child["status"] == "Conflict" and child["role"] == "Child" and child["ownershipEvidence"] and
            {"convention", "declared", "identity", "transition"} <= {e["kind"] for e in child["evidence"]},
            "declared child")
    require(all(b["reason"] == "domain-owner-conflict" for b in conflict["boundaries"]
                if b["site"]["kind"] != "reference"), "conflict bypass")
    require(review(conflict, INVOICE)["status"] == "Declared", "independent root")
    order.write_text(original + """
public sealed class Cart : IAggregateRoot {
    readonly List<Order> orders = new();
    public void Open() => orders.Add(new Order());
}""")
    parent = review(scan(MODEL), ORDER)
    require(parent["status"] == "Conflict" and all(e in parent["evidence"] for e in root["evidence"]),
            "root conflict erased prior evidence")
    order.write_text(original + """
public sealed class Shared {
    readonly List<Line> items = new();
    public void Keep(Line borrowed) => items.Add(borrowed);
}""")
    shared = scan(MODEL)
    require([e["role"] for e in shared["ownership"]] == ["Unresolved", "Unresolved"], "shared child")
    require(not any(b["decision"] == "Violation" for b in shared["boundaries"]
                    if b["site"]["kind"] != "reference"), "shared ownership enforced")
    for mutation in [original.replace("lines.Add(item);", "GC.KeepAlive(item);"),
                     original.replace("lines.Add(item);", "GC.KeepAlive(item); lines.Add(item);"),
                     original.replace("=> new Line { Id = number };", "=> Cached; public static Line Cached = new();"),
                     original.replace("lines.Add(item);", "lines.Add(item); var alias = lines; alias.Add(First);"),
                     original.replace("lines.Add(item);", "lines.Add(item); lines[0] = First;"),
                     original.replace("lines.Add(item);", "lines.Add(item); lines.Add(new Line[] { new() }[0]);")]:
        order.write_text(mutation)
        require(edge(scan(MODEL))["role"] == "Unresolved", "unproven creation or insertion")
    order.write_text(original)
    # A constructor may legally replace a readonly field, including via an out argument.
    # Insertion through an alias or deconstruction can introduce borrowed elements.
    for code, reason in [
        ("public Order(List<Line> x) { (lines, _) = (x, 0); }", "unknown-storage"),
        ("public Order(List<Line> x) { ref var dst = ref lines; dst = x; }", "unknown-storage"),
        ("public Order(List<Line> x) { Copy(x, out lines); } "
         "static void Copy(List<Line> x, out List<Line> dst) => dst = x;", "unknown-storage"),
        ("public void Mix(Line x) { (lines[0], _) = (x, 0); }", "unknown-origin"),
        ("public void Mix(Line x) { IList<Line> alias = lines; alias.Add(x); }", "unknown-origin"),
        ("public void Mix(Line x) { var alias = lines; alias.Add(x); alias = new(); }", "unknown-origin"),
    ]:
        order.write_text(original.replace("public void Add", code + "\n    public void Add"))
        uncertain = scan(MODEL)
        require(reason in evidence(uncertain) and edge(uncertain)["role"] == "Unresolved" and
                edge(uncertain)["persistence"] == "Unknown", ("stale ownership", code))
        require(all(b["decision"] == "Review" for b in uncertain["boundaries"]
                    if b["site"]["kind"] != "reference"), ("enforced uncertain edge", code))
    order.write_text(original)
    application.write_text(checkout.replace("order.First.Read();", """
        System.Collections.Generic.IList<Line> view = order.Leaked;
        view.Clear(); // interface-clear
        view.Insert(0, order.First); // interface-insert
        (order.First.Units, _) = (7, 0); // tuple-write
        var rebound = order.Leaked;
        ref var target = ref rebound;
        target = new();
        rebound.Clear(); // rebound
        var conditional = order?.Leaked;
        conditional?.RemoveAt(0); // conditional
    """))
    checks = {"interface-clear": "Violation", "interface-insert": "Violation",
              "tuple-write": "Violation", "rebound": "Review", "conditional": "Violation"}
    lines = application.read_text().splitlines()
    observed = [(lines[b["site"]["line"] - 1].split("// ")[-1], b["decision"])
                for b in scan(MODEL)["boundaries"] if b["site"]["file"] == "App/Checkout.cs"]
    require(sorted((k, v) for k, v in observed if k in checks) == sorted(checks.items()), observed)
    application.write_text(checkout)
    # A concrete repository can save a child without implementing an interface.
    order.write_text(original + "\npublic class Lines { public void Save(Line line) {} }")
    application.write_text(checkout.replace("repo.Save(order);", "repo.Save(order); new Lines().Save(order.First);"))
    independent = scan(MODEL)
    require("child-save" in evidence(independent) and review(independent, LINE)["status"] == "Conflict" and
            edge(independent)["persistence"] == "Unknown", "concrete child save")
    order.write_text(original)
    application.write_text(checkout)
    scan(dict(MODEL, reviewedBy=""), invalid=True)
    scan(dict(MODEL, boundaries=[dict(MODEL["boundaries"][0], collection="wrong")]), invalid=True)
    scan(dict(MODEL, forbiddenReferences=[{"from": ORDER, "to": LINE}]), invalid=True)
    scan(dict(MODEL, boundaries=MODEL["boundaries"] * 2), invalid=True)
    print("Ownership, persistence, evidence precedence and 10 labeled boundary decisions passed")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        verify(Path(directory))
