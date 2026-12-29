"""Test only the instructions emitted by the packaged CLI for a disposable project."""
import json
import subprocess

import effect_guidance


def exercise(source, cli, major):
    source.write_text("""using System;
using Clock = System.DateTime;
namespace Shop;
public static class Order<T>
{
    public static bool IsDue(DateTime cutoff) => Clock.UtcNow >= cutoff;
    public static DateTime BusinessDay => DateTime.Today;
    public static DateTimeOffset Stamp() => DateTimeOffset.Now;
    public static DateTimeOffset StampUtc() => DateTimeOffset.UtcNow;
    public static DateTime GetLocal() => DateTime.Now;
    public static Guid NextId() => Guid.NewGuid();
    public static string Label() => nameof(DateTime.UtcNow);
    public static int Invoke(Func<int> f) => f();
    public static int Read(DateTime now) => now.Day;
    public static System.Linq.Expressions.Expression<Func<DateTime>> Query() => () => DateTime.Now;
    public static Func<DateTime> Deferred() => () => Clock.UtcNow;
    public static DateTime Nested() {
        static DateTime ReadClock() => DateTime.Now;
        return ReadClock();
    }
    public static bool FromTuple((DateTime Cutoff, int Id) order) => Clock.UtcNow >= order.Cutoff;
    public static void Log(System.Collections.Generic.List<DateTime> timestamps) => timestamps?.Add(Clock.UtcNow);
}
""")
    blocked = json.loads(cli("check", "--format", "json", code=1))
    assert blocked["status"] == "block" and blocked["exit"] == 1
    issues = blocked["diagnostics"]
    assert all(not {"clock", "site", "anchor"}.intersection(d) for d in issues)
    assert all("guidance" not in d for d in issues if d["line"] in (12, 14, 15))
    assert [(d["line"], d["guidance"]["category"]) for d in issues if d["line"] in (11, 13)] == [
        (11, "id-generation"), (13, "unresolved-call")]
    assert {12, 15} <= {d["line"] for d in issues if d["id"] == "FC012"}  # nameof and quoted lambda
    assert any(d["id"] == "FC012U" for d in issues)
    assert any("NewGuid" in d["message"] for d in issues)
    guides = {d["line"]: d["guidance"] for d in issues if d.get("guidance", {}).get("category") == "clock-read"}
    assert {line: g["operation"] for line, g in guides.items()} == {
        6: "System.DateTime.UtcNow", 7: "System.DateTime.Today", 8: "System.DateTimeOffset.Now",
        9: "System.DateTimeOffset.UtcNow", 10: "System.DateTime.Now",
        16: "System.DateTime.UtcNow", 18: "System.DateTime.Now",
        21: "System.DateTime.UtcNow", 22: "System.DateTime.UtcNow"
    }, guides
    assert guides[6]["member"] == "Shop.Order<T>.IsDue(System.DateTime)"
    assert "business" in guides[7]["suggestedFix"] and "midnight" in guides[7]["suggestedTest"]
    for line in [8, 10]:
        assert "zone" in guides[line]["possibleImpact"] and "zone" in guides[line]["suggestedFix"]
    assert "offset" in guides[9]["suggestedTest"]
    assert guides[16]["member"] == "Shop.Order<T>.Deferred() / anonymous function"
    assert "when each decision runs" in guides[16]["suggestedFix"]
    assert guides[18]["member"] == "Shop.Order<T>.Nested() / ReadClock()"
    # Tuple reads stay transparent. On the next line the external mutation and
    # its argument are distinct FC012 findings at different source locations.
    assert len([d for d in issues if d["line"] == 21]) == 1
    mutation, read = sorted((d for d in issues if d["line"] == 22), key=lambda d: d["column"])
    assert mutation["id"] == read["id"] == "FC012" and mutation["guidance"]["category"] == "external-mutation"
    assert mutation["message"].startswith("External collection mutation:") and read["guidance"] == guides[22]
    assert all(g["category"] == "clock-read" and "Roslyn" in g["evidence"] for g in guides.values())

    # Recompile the exact examples and check them with the same policy. Keep test execution
    # in a separate console project so its effects do not become part of the consumer Core.
    examples = "using System;\n" + "\n".join(
        f"public static class Example{line} {{ public {g['example']} }}" for line, g in guides.items())
    examples += effect_guidance.exercise(source, cli)
    source.write_text(examples)
    assert json.loads(cli("check", "--format", "json"))["diagnostics"] == []
    runner = source.parent.parent / "ClockTests"
    runner.mkdir()
    (runner / "NuGet.Config").write_text('<configuration><packageSources><clear/></packageSources></configuration>')
    (runner / "ClockTests.csproj").write_text(
        f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{major}.0</TargetFramework>'
        '<OutputType>Exe</OutputType></PropertyGroup></Project>')
    (runner / "Program.cs").write_text("""using System;
var cutoff = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
foreach (int ticks in new[] {-1, 0, 1})
{
    var now = cutoff.AddTicks(ticks);
    if (Example6.IsDue(cutoff, now) != (ticks >= 0)) throw new Exception("UTC cutoff");
    var local = DateTime.SpecifyKind(cutoff, DateTimeKind.Unspecified);
    if (Example10.IsDue(local, local.AddTicks(ticks)) != (ticks >= 0)) throw new Exception("Local cutoff");
}
var midnight = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.FromHours(7));
var due = new DateOnly(2026, 1, 2);
if (Example7.IsDue(due, DateOnly.FromDateTime(midnight.AddTicks(-1).Date)) ||
    !Example7.IsDue(due, DateOnly.FromDateTime(midnight.Date))) throw new Exception("Business date");
if (!Example8.Create(1, midnight).CreatedAt.EqualsExact(midnight) ||
    !Example9.Create(1, midnight.ToUniversalTime()).CreatedAt.EqualsExact(midnight.ToUniversalTime()))
    throw new Exception("Offset");
""" + effect_guidance.ASSERTIONS + examples.removeprefix("using System;\n"))
    subprocess.run(["dotnet", "run", "-c", "Release"], cwd=runner, check=True, timeout=120)
    if major == 11:
        check_large_report(source, cli)
    print("Clock and five additional guidance categories verified with controls and executable examples", flush=True)


def check_large_report(source, cli):
    # A long Unicode signature exercises both byte limits with about 1,000 reads.
    # At 980 the receipt fits but expanded guidance overflows the dashboard.
    # At 1,060 even the compact clock metadata would force premature grouping.
    owner = "ก" * 250
    parameters = ", ".join(f"{owner} arg{i}" for i in range(10))
    for count in (980, 1060):
        source.write_text(f"public class {owner} {{ public void Read({parameters}) {{\n" +
                          "{ var now = System.DateTime.UtcNow; }\n" * count + "} }\n", encoding="utf-8")
        raw = cli("check", "--format", "json", code=1)
        doc = json.loads(raw)
        assert doc["status"] == "block" and "summary" not in doc
        assert len(raw.encode()) <= 16 * 1024 * 1024
        assert len(doc["diagnostics"]) == count
        assert all(d["id"] == "FC012" and "clock" not in d and "site" not in d and "guidance" not in d
                   for d in doc["diagnostics"])
