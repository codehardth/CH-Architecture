"""Entity writes under an approved selection. Only proven storage of the entity itself moves to review."""
import json
from pathlib import Path
import subprocess

FIXTURE = "Entity write controls"
SHARED = """namespace Shared;
public abstract class Remote { protected int remote; public int Far { get; protected set; } }
public sealed class Ledger { int n; public void operator +=(int x) { n += x; System.Console.WriteLine(); } public void operator ++() { n++; } }
public interface ILedger { void operator +=(int x); }
public readonly record struct Money(decimal Value) {
    public static implicit operator decimal(Money m) { System.Console.WriteLine(); return m.Value; }
    public static implicit operator Money(decimal m) { System.Console.WriteLine(); return new(m); }
    public static Money operator +(Money a, int b) { System.Console.WriteLine(); return new(a.Value + b); }
}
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
    protected Shared.Ledger ledger;
    protected Shared.ILedger board;
    protected Wallet wallet;
    protected Shared.Money price;
    protected TimeSpan length;
    protected DateTime due;
    protected Amount amount;
    protected string text;
    protected decimal rate;
    protected DateTimeOffset seen;
    protected System.Numerics.BigInteger big;
    protected System.Numerics.Vector2 at;
    protected int? maybe;
    protected DayOfWeek day;
    protected char letter;
    protected List<Line> lines;
    protected ref int Alias => ref total;
    public void InBase() => total++;
}
public class Line { public int Quantity { get; set; } public Line Next { get; set; } }
public class Wallet { int balance; public void operator +=(int x) { balance += x; } }
public readonly record struct Amount(int Value) { public static Amount operator +(Amount a, int b) => new(a.Value + b); }
public struct Point { public int X; }
public class Stock<T> { int units; public void Take() => units--; }
public class Counter(int start, Line shared) {
    int seen;
    Point at;
    static readonly int[] table = new int[1];
    public int Seen { set { seen = value; } }
    public void Captured() => start++;
    public void CapturedObject() { shared.Quantity = 1; }
    public void Part() { at.X = 1; }
    public void Table() { table[0] = 1; }
    public void Cast() { ((Counter)this).seen = 1; }
    public void Build() { var x = new Line { Next = { Quantity = 1 } }; }
    public void Maybe() { shared?.Quantity = 1; }
}
public sealed partial class Order : Keyed<string> {
    int own;
    readonly Line line = new();
    Wallet mine;
    Shared.Money cost;
    int Floor { get => field < 0 ? 0 : field; set; }
    public void OwnFloor() => Floor++;
    public void OwnOperator() { mine += 1; }
    public void OwnExternal() { cost += 1; }
    public void Operator() { wallet += 1; }
    public void ExternalOperator() { ledger += 1; }
    public void ExternalIncrement() { ledger++; }
    public void InterfaceOperator() { board += 1; }
    public void ExternalStatic() { price += 1; }
    public void KnownOperators() { length += TimeSpan.Zero; due += length; amount += 1; text += "x"; rate += 1; seen += length; big += 1; big++; at += at; maybe++; day++; letter++; rate++; }
    public void ExternalConversion() { price++; }
    public void FromEnd() { lines[^1] = null; }
    public void InsideFromEnd() { lines[^1].Quantity = 1; }
    public void MaybeChild() { line?.Quantity = 1; }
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
REVIEW = {"Own", "OwnAuto", "InheritedField", "InheritedAuto", "InheritedGeneric", "InheritedBase", "AssignCounted", "SameLine",
          "OwnFloor", "KnownOperators"}
BLOCKED = {
    "IncrementCounted": "own-member-write", "Virtual": "own-member-write", "CustomSetter": "own-member-write",
    "PartialSetter": "own-member-write", "Aliased": "own-member-write", "OtherProjectField": "own-member-write",
    "OtherProjectAuto": "own-member-write", "Late": "own-member-write", "Static": "static-write",
    "Child": "member-object-write", "Other": "other-object-write", "OtherInherited": "other-object-write",
    "Argument": "other-object-write", "MaybeChild": "member-object-write",
    "FromEnd": "member-object-write", "InsideFromEnd": "member-object-write",
    # An instance operator changes the other object. An operator from another project is not analyzed.
    **{n: "member-object-write" for n in ("OwnOperator", "Operator", "ExternalOperator", "ExternalIncrement", "InterfaceOperator")},
    "OwnExternal": "own-member-write", "ExternalStatic": "own-member-write", "ExternalConversion": "own-member-write",
}
OTHERS = {
    "Counter.set_Seen": "self-write", "Counter.Captured": "own-member-write", "Counter.CapturedObject": "member-object-write",
    "Counter.Part": "own-member-write", "Counter.Table": "static-write", "Counter.Cast": "own-member-write",
    "Counter.Build": "other-object-write", "Counter.Maybe": "member-object-write", "Stock`1.Take": "self-write",
}


def install(root, feed):
    """Return a function that scans the model and lists what each member's write reports for an entity selection."""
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
                found[member] = row["key"]["rule"], row["categories"][0]["category"] if row.get("categories") else None
        clocks = [r for r in report["baseline"]["changes"] if "UtcNow" in (r["message"] or "")]
        assert [r["key"]["rule"] for r in clocks] == ["FC012"] and clocks[0]["key"]["subject"] == "M:Shop.Order.SameLine"
        return found

    return writes


def labels(found, pragmatic):
    """Compare with the expected rule for each write in Order. Every case is a write, so none is clean."""
    expected = {n: "FC012M" if pragmatic and n in REVIEW else "FC012" for n in REVIEW | set(BLOCKED)}
    actual = {n: found.get("Order." + n, ("none",))[0] for n in expected}
    blocks = [n for n, rule in expected.items() if rule == "FC012"]
    return dict(reviewed=len(expected), clean=0, requiredBlocks=len(blocks), falsePositives=0,
                exact=sum(actual[n] == expected[n] for n in expected), missedViolations=sum(actual[n] != "FC012" for n in blocks))


def exercise(root, feed):
    writes = install(root, feed)
    strict = writes([])
    assert {rule for rule, _ in strict.values()} == {"FC012"}
    order = {name.removeprefix("Order."): value for name, value in strict.items() if name.startswith("Order.")}
    assert set(order) - {"set_Part"} == REVIEW | set(BLOCKED), order
    kinds = {"Own": "self-write", "OwnAuto": "self-write", "OwnFloor": "self-write",
             **{n: "inherited-write" for n in REVIEW - {"Own", "OwnAuto", "OwnFloor"}}, **BLOCKED}
    assert {n: order[n][1] for n in kinds} == kinds, {n: order[n][1] for n in kinds if order[n][1] != kinds[n]}
    assert {n: strict[n][1] for n in OTHERS} == OTHERS, {n: strict[n][1] for n in OTHERS}

    approved = writes(["Shop.Order"])
    for name, (rule, category) in approved.items():
        expected = "FC012M" if name.removeprefix("Order.") in REVIEW and name.startswith("Order.") else "FC012"
        assert rule == expected, (name, rule, category)
    # The published comparison must describe the package under test.
    for group in json.loads(Path(__file__).with_name("preview2.json").read_bytes())["accuracy"]:
        if group["fixture"] == FIXTURE:
            pragmatic = group["policy"] == "Pragmatic"
            assert group["runs"][-1]["labels"] == labels(approved if pragmatic else strict, pragmatic), group
    # Neither a base class nor a sibling passes its approval on.
    assert set(writes(["Shop.Invoice"]).items()) ^ set(strict.items()) == {
        ("Invoice.Bill", ("FC012", "inherited-write")), ("Invoice.Bill", ("FC012M", "inherited-write"))}
    print("Inherited storage, other objects, unverified setters and a clock read on the same line passed", flush=True)
