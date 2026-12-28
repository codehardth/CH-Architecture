"""Test only the instructions emitted by the packaged CLI for a disposable project."""
import json
import subprocess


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
}
""")
    blocked = json.loads(cli("check", "--format", "json", code=1))
    assert blocked["status"] == "block" and blocked["exit"] == 1
    issues = blocked["diagnostics"]
    assert all("clock" not in d and "anchor" not in d for d in issues)
    assert all("guidance" not in d for d in issues if d["line"] >= 11)
    assert any(d["id"] == "FC012U" for d in issues)
    assert any("NewGuid" in d["message"] for d in issues)
    guides = {d["line"]: d["guidance"] for d in issues if "guidance" in d}
    assert {line: g["operation"] for line, g in guides.items()} == {
        6: "System.DateTime.UtcNow", 7: "System.DateTime.Today", 8: "System.DateTimeOffset.Now",
        9: "System.DateTimeOffset.UtcNow", 10: "System.DateTime.Now"
    }, guides
    assert guides[6]["member"] == "Shop.Order<T>.IsDue(System.DateTime)"
    assert "business" in guides[7]["suggestedFix"] and "midnight" in guides[7]["suggestedTest"]
    for line in [8, 10]:
        assert "zone" in guides[line]["possibleImpact"] and "zone" in guides[line]["suggestedFix"]
    assert "offset" in guides[9]["suggestedTest"]
    assert all(g["category"] == "clock-read" and "Roslyn" in g["evidence"] for g in guides.values())

    # Recompile the exact examples and check them with the same policy. Keep test execution
    # in a separate console project so its effects do not become part of the consumer Core.
    examples = "using System;\n" + "\n".join(
        f"public static class Example{line} {{ public {g['example']} }}" for line, g in guides.items())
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
""" + examples.removeprefix("using System;\n"))
    subprocess.run(["dotnet", "run", "-c", "Release"], cwd=runner, check=True, timeout=120)
    print("Clock guidance verified for five APIs, controls and executable examples", flush=True)
