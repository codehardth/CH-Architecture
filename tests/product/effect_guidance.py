"""Check packaged guidance, including counterexamples that share the same FC012 message."""
import json

from html_report import Page

SOURCE = """using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Identifier = System.Guid;
namespace Shop;
public interface IPrice { int Quote(int count); }
public static class Order
{
    public static Guid Create() => Identifier.NewGuid();
    public static Guid Create7(DateTimeOffset stamp) => Guid.CreateVersion7(stamp);
    public static int Draw(Random random) => random.Next(1, 7);
    public static double Chance() => Random.Shared.NextDouble();
    public static void Add(List<int> items) => items.Add(1);
    public static void Sort(List<int> items) => items.Sort();
    public static int Rate = 3;
    public static int Charge(int count) => count * Rate;
    public static int Quote(IPrice price) => price.Quote(3);
    public static int Invoke(Func<int> price) => price();
    public static Func<Guid> MethodGroup() => Guid.NewGuid;
    public static Expression<Func<Guid>> Query() => () => Guid.NewGuid();
    public static string Name() => nameof(Rate);
    public static void Local() { var values = new List<int>(); values.Add(1); }
    public static Func<Guid> Deferred() => () => Guid.NewGuid();
    public static Guid Create7() => Guid.CreateVersion7();
    public static void Bytes(Random random, byte[] data) => random.NextBytes(data);
    public static long Large(Random random) => random.NextInt64();
    public static float Small(Random random) => random.NextSingle();
    public static int Current { get; set; }
    public static Func<int, int> Bound(IPrice price) => price.Quote;
    public static int Cached =
        Cached + 1;
    public static void Fill(Random random, Span<byte> data) => random.NextBytes(data);
    public static void Append(List<List<int>> groups, List<int> group) => groups.Add(group);
}
public interface ISource { static int Fixed() => 1; static abstract int Resolve(); }
public class PriceBase { public virtual int Price() => 1; }
public class Derived : PriceBase
{
    public int Direct() => base.Price();
    public int Fixed() => ISource.Fixed();
    public int Virtual(PriceBase source) => source.Price();
    public int Generic<T>() where T : ISource => T.Resolve();
}
"""


def exercise(source, cli):
    source.write_text(SOURCE)
    doc = json.loads(cli("check", "--format", "json", code=1))
    issues = doc["diagnostics"]
    assert doc["status"] == "block" and doc["exit"] == 1
    assert all(not {"anchor", "clock", "site"}.intersection(d) for d in issues)
    guided = [d for d in issues if "guidance" in d]
    by_line = {d["line"]: d["guidance"] for d in guided}
    assert len(by_line) == len(guided)
    assert {line: g["category"] for line, g in by_line.items()} == {
        9: "id-generation", 10: "id-generation", 11: "randomness", 12: "randomness",
        13: "external-mutation", 14: "external-mutation", 15: "mutable-global-state",
        16: "mutable-global-state", 17: "unresolved-call", 18: "unresolved-call",
        23: "id-generation", 24: "id-generation", 25: "randomness", 26: "randomness",
        27: "randomness", 28: "mutable-global-state",
        30: "mutable-global-state", 31: "mutable-global-state",
        32: "randomness", 33: "external-mutation", 41: "unresolved-call", 42: "unresolved-call"
    }, by_line
    assert by_line[9]["operation"] == "System.Guid.NewGuid()"
    assert by_line[12]["operation"] == "System.Random.NextDouble()"
    assert by_line[15]["member"] == "Shop.Order.Rate" == by_line[16]["operation"]
    assert by_line[17]["operation"] == "Shop.IPrice.Quote(int)"
    assert "could not verify" in by_line[18]["evidence"]
    assert by_line[23]["member"].endswith(" / anonymous function")
    assert by_line[30]["member"] == by_line[31]["member"] == by_line[31]["operation"]
    assert "declaration" in by_line[30]["evidence"] and "reference" in by_line[31]["evidence"]
    # The policy still flags these two calls. Both targets are statically bound.
    assert {39, 40} <= {d["line"] for d in issues if d["id"] == "FC012U" and "guidance" not in d}
    assert {19, 20, 21, 29} <= {d["line"] for d in issues if "guidance" not in d}
    assert not any(d["line"] == 22 for d in issues)
    assert any(d["line"] == 14 and d["id"] == "FC012U" and "guidance" not in d for d in issues)
    assert any(d["line"] == 12 and "Shared" in d["message"] and "guidance" not in d for d in issues)
    for d in guided:
        expected = ("FC012U", "warning") if d["line"] in (17, 18, 41, 42) else ("FC012", "error")
        assert (d["id"], d["severity"]) == expected
        assert d["guidance"]["operation"] in d["message"]
    page = Page(cli("check", "--format", "html", code=1))
    assert page.doc == doc
    text = cli("check", code=1)
    assert all(value in page.visible and value in text for g in by_line.values() for value in g.values())
    results = json.loads(cli("check", "--format", "sarif", code=1))["runs"][0]["results"]
    assert [r.get("properties", {}).get("guidance") for r in results] == [d.get("guidance") for d in issues]

    report = source.with_name("effects.json")
    report.write_text(json.dumps(doc))
    source.with_name("team.json").write_text(json.dumps({
        "schema": "ch.architecture.team/1",
        "reports": [{"repository": "demo/shop", "revision": "a" * 40, "file": report.name}]
    }))
    team = json.loads(cli("dashboard", "--input", "team.json", "--format", "json", code=1))
    assert team["repositories"][0]["reports"][0]["report"]["diagnostics"] == issues
    invalid = [dict(issues[0], guidance=by_line[11])]
    # An unsupported operation can also occur in both the message and the advice.
    for line, operation in [(12, "System.Random.NextDouble(int)"),
                            (13, "System.Collections.Generic.List<int>.Contains(int)")]:
        finding = next(d for d in guided if d["line"] == line)
        guide = finding["guidance"]
        invalid.append(dict(finding, guidance=dict(guide, operation=operation),
                            message=finding["message"].replace(guide["operation"], operation)))
    for finding in invalid:
        report.write_text(json.dumps(dict(doc, diagnostics=[finding])))
        damaged = json.loads(cli("dashboard", "--input", "team.json", "--format", "json", code=2))
        assert damaged["repositories"][0]["reports"][0]["report"]["diagnostics"][0]["id"] == "DASH002"

    # Compile the exact examples as part of the clean Core and execute them in the separate runner.
    return "".join(f"\npublic static class Effect{line} {{ public {g['example']} }}" for line, g in by_line.items())


ASSERTIONS = """
var id = Guid.Parse("00000000-0000-0000-0000-000000000001");
if (Effect9.Create(id, 2).Id != id || Effect9.Create(id, 2) != Effect9.Create(id, 2) ||
    Effect9.Create(Guid.Empty, 2).Id != Guid.Empty) throw new Exception("Retry identity");
for (int i = 0; i < 2; i++)
    if (!Effect11.Wins(4, 5) || Effect11.Wins(5, 5)) throw new Exception("Draw boundary");
var items = new System.Collections.Generic.List<int> { 7 };
var change = Effect13.PlanAppend(items.Count, 9);
if (change != (1, 9) || change != Effect13.PlanAppend(items.Count, 9) ||
    items.Count != 1 || items[0] != 7) throw new Exception("Input changed");
items.Insert(change.Position, change.Item);
if (items.Count != 2 || items[1] != 9) throw new Exception("Apply once");
if (Effect16.Charge(2, 3) != 6 || Effect16.Charge(2, 5) != 10 || Effect16.Charge(2, 3) != 6)
    throw new Exception("Shared state");
int calls = 0;
int Price() { calls++; return 7; }
int Total(int n) => n == 0 ? 0 : Effect17.Total(n, Price());
if (Total(0) != 0 || calls != 0 || Total(2) != 14 || calls != 1 || Effect17.Total(2, 7) != 14)
    throw new Exception("Provider call order");
"""
