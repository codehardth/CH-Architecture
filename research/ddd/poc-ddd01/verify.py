"""Compare production-independent labels after running discovery without a map."""
from pathlib import Path
import json
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
DLL = HERE / "bin/Release/net10.0/Discovery.dll"
FIXTURES = HERE / "fixtures"
D06 = HERE.parent / "poc-ddd06"


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def scan(folder, invalid=False):
    result = subprocess.run(["dotnet", DLL, folder], capture_output=True, timeout=90, text=True)
    if invalid:
        require(result.returncode != 0 and not result.stdout, "invalid input produced a map")
        return
    require(result.returncode == 0, result.stderr)
    data = json.loads(result.stdout)
    require(data["mode"] == "review-only" and data["schema"] == "ch.ddd.discovery/1", "wrong mode")
    for group in ("contexts", "aggregates"):
        rows = data[group]
        require(len(rows) == len({r["type"] for r in rows}), "duplicate type")
        for row in rows:
            require(row["evidence"], row)
            for fact in row["evidence"]:
                require(0 < fact["line"] <= len((folder / fact["file"]).read_text().splitlines()), fact)
    return data


def project(data):
    return {"contexts": {r["type"]: [r["candidate"], r["status"]] for r in data["contexts"]},
            "aggregates": {r["type"]: [r["status"], r["owners"]] for r in data["aggregates"]}}


def verify():
    data = scan(FIXTURES)
    expected = project(data)
    for group, path in [("contexts", HERE / "map.json"), ("aggregates", D06 / "lifecycle.json")]:
        labels = json.loads(path.read_bytes())
        require(expected[group] == labels[group], (group, expected[group]))
        snapshot = json.loads((path.parent / "results/evidence.json").read_bytes())
        compact = [{**row, "evidence": [
            f"{f['kind']} {f['target']} @ {f['file']}:{f['line']}" for f in row["evidence"]
        ]} for row in data[group]]
        require(snapshot[group] == compact, f"{group} evidence changed")
    order = "Modules/Shop.Sales.Domain.Order"
    invoice = "Modules/Shop.Billing.Domain.Invoice"
    line = "Modules/Shop.Sales.Domain.Line"
    evidence = {r["type"]: r["evidence"] for r in data["contexts"]}
    require(any(f["kind"] == "identity" and f["target"].endswith(".Entity") for f in evidence[invoice]), "base ID")
    require(any(f["kind"] == "identity" and f["target"] == order for f in evidence[order]), "own ID")
    for root in (order, invoice):
        require({"guard", "transition", "store", "persist"} <= {f["kind"] for f in evidence[root]}, root)
    require({"publish", "handle"} <= {f["kind"] for f in evidence[order + "Placed"]}, "missing message trace")
    with tempfile.TemporaryDirectory() as tmp:
        copy = Path(tmp) / "sample"
        shutil.copytree(FIXTURES, copy)
        policy = copy / "architecture.yaml"
        policy.write_text("profile: strict\n")
        require(data == scan(copy), "policy or location changed output")
        require(policy.read_text() == "profile: strict\n", "policy was modified")
        archive = copy / "Worker/Conflict.cs"
        text = archive.read_text()
        archive.write_text(text.replace("Save(OrderPlaced item)", "Save(Line item)")
                           .replace("Publish(OrderPlaced message)", "Publish(Invoice message)"))
        changed = project(scan(copy))
        require(changed["aggregates"][line][0] == "conflict", "independent child persistence")
        require(changed["contexts"]["Worker/Shop.Shared.IRelay"][0] == "Billing", "message change ignored")
        archive.write_text(text.replace("Shop.Shared", "Shop.Billing.Application"))
        require(project(scan(copy))["contexts"][order + "Placed"][1] == "conflict", "foreign store")
        sales = copy / "Modules/Sales.cs"
        sales.write_text(sales.read_text().replace("void Save(Order order)", "void Archive(Order order)"))
        worker = copy / "Worker/Checkout.cs"
        worker.write_text(worker.read_text().replace("store.Save(order)", "store.Archive(order)"))
        require(project(scan(copy))["aggregates"][order][0] == "uncertain", "missing store")
        worker.write_text("invalid C#")
        scan(copy, invalid=True)
    print("13 context assignments, 4 lifecycle labels, evidence and mutation controls passed")


if __name__ == "__main__":
    verify()
