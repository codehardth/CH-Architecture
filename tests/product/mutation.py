"""Entity writes under an approved selection. Only proven storage of the entity itself moves to review."""
import json
import subprocess

SHARED = """namespace Shared;
public abstract class Remote { protected int remote; public int Far { get; protected set; } }
"""
MODEL = """using System;
using System.Collections.Generic;
using System.Linq;
namespace Shop;
public abstract class Keyed<T> : Shared.Remote {
    protected int total;
    public T Tag { get; protected set; }
    public int Size { get; protected set; }
    public virtual int Open { get; set; }
    public int Custom { get => total; set { if (value > 0) total = value; } }
    public int Counted { get => field + 1; protected set; }
    protected static int Shared1;
    protected ref int Alias => ref total;
    public void InBase() => total++;
}
public class Line { public int Quantity { get; set; } }
public sealed partial class Order : Keyed<string> {
    int own;
    readonly Line line = new();
    public int State { get; private set; }
    public partial int Part { get; set; }
    public void Own() => own++;
    public void OwnAuto() { State = 1; }
    public void InheritedField() => total += 2;
    public void InheritedAuto() { Size = 3; }
    public void InheritedGeneric() { this.Tag = "x"; }
    public void InheritedBase() { base.Size++; }
    public void AssignCounted() { Counted = 1; }
    public void IncrementCounted() { Counted++; }
    public void Virtual() { Open = 1; }
    public void CustomSetter() { Custom = 1; }
    public void PartialSetter() { Part = 1; }
    public void Aliased() { Alias = 1; }
    public void OtherProjectField() { remote = 1; }
    public void OtherProjectAuto() { Far = 1; }
    public void Static() { Shared1 = 1; }
    public void Child() { line.Quantity = 1; }
    public void Other(Order order) { order.own = 1; }
    public void OtherInherited(Order order) { order.total = 1; }
    public void Argument(Line given) { given.Quantity = 1; }
    public Action Late() => () => total = 1;
    public int SameLine() { total = 1; return DateTime.UtcNow.Day; }
}
public sealed partial class Order { public partial int Part { get => field; set { field = value; Console.WriteLine(); } } }
public sealed class Invoice : Keyed<string> { public void Bill() => total++; }
"""
# What each member still reports after Shop.Order is approved, by rule and category.
REVIEW = {"Own", "OwnAuto", "InheritedField", "InheritedAuto", "InheritedGeneric", "InheritedBase", "AssignCounted", "SameLine"}
BLOCKED = {
    "IncrementCounted": "own-member-write", "Virtual": "own-member-write", "CustomSetter": "own-member-write",
    "PartialSetter": "own-member-write", "Aliased": "own-member-write", "OtherProjectField": "own-member-write",
    "OtherProjectAuto": "own-member-write", "Late": "own-member-write", "Static": "static-write",
    "Child": "member-object-write", "Other": "other-object-write", "OtherInherited": "other-object-write",
    "Argument": "other-object-write",
}


def exercise(root, feed):
    version = json.loads((feed / "manifest.json").read_bytes())["version"]
    app = root / "Mutation"
    (app / "Shared").mkdir(parents=True)
    (app / "Shop").mkdir()
    (app / "NuGet.Config").write_text('<configuration><packageSources><clear/>'
                                      f'<add key="local" value="{feed}"/></packageSources></configuration>')
    project = ('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
               '<LangVersion>14</LangVersion></PropertyGroup>{}</Project>')
    (app / "Shared/Shared.csproj").write_text(project.format(""))
    (app / "Shared/Remote.cs").write_text(SHARED)
    (app / "Shop/Shop.csproj").write_text(project.format(
        '<ItemGroup><ProjectReference Include="../Shared/Shared.csproj"/></ItemGroup>'))
    (app / "Shop/Model.cs").write_text(MODEL)
    tool = root / "mutation-tools/ch-arch"

    def run(*args, code=0):
        result = subprocess.run([str(a) for a in args], cwd=app, capture_output=True, text=True, timeout=300)
        assert result.returncode == code, (args, result.returncode, result.stdout[-1100:], result.stderr[-500:])
        return result.stdout

    run("dotnet", "tool", "install", "--tool-path", tool.parent, "CH.Architecture", "--version", version)
    run(tool, "init", "--template", "fcis", "--project", "Shop/Shop.csproj")
    policy = app / "architecture.yaml"
    base = policy.read_text()

    def writes(entities):
        policy.write_text(base + (f"purity:\n  profile: pragmatic\n  entities: [{', '.join(entities)}]\n" if entities else ""))
        report = json.loads(run(tool, "adopt", "--project", "Shop/Shop.csproj", "--format", "json", code=1))
        found = {}
        for row in report["baseline"]["changes"]:
            if row["message"].startswith(("Non-local write", "Review direct state change")):
                member = row["key"]["subject"].split("(")[0].removeprefix("M:Shop.")
                assert member not in found or row["key"]["rule"] == found[member][0], row
                found[member] = row["key"]["rule"], row["category"]
        clocks = [r for r in report["baseline"]["changes"] if "UtcNow" in (r["message"] or "")]
        assert [r["key"]["rule"] for r in clocks] == ["FC012"] and clocks[0]["key"]["subject"] == "M:Shop.Order.SameLine"
        return found

    strict = writes([])
    assert {rule for rule, _ in strict.values()} == {"FC012"}
    order = {name.removeprefix("Order."): value for name, value in strict.items() if name.startswith("Order.")}
    assert set(order) - {"set_Part"} == REVIEW | set(BLOCKED), order
    kinds = {"Own": "self-write", "OwnAuto": "self-write", **{n: "inherited-write" for n in REVIEW - {"Own", "OwnAuto"}}, **BLOCKED}
    assert {n: order[n][1] for n in kinds} == kinds, order

    approved = writes(["Shop.Order"])
    for name, (rule, category) in approved.items():
        expected = "FC012M" if name.removeprefix("Order.") in REVIEW and name.startswith("Order.") else "FC012"
        assert rule == expected, (name, rule, category)
    # Neither a base class nor a sibling passes its approval on.
    assert set(writes(["Shop.Invoice"]).items()) ^ set(strict.items()) == {
        ("Invoice.Bill", ("FC012", "inherited-write")), ("Invoice.Bill", ("FC012M", "inherited-write"))}
    print("Inherited storage, other objects, unverified setters and a clock read on the same line passed", flush=True)
