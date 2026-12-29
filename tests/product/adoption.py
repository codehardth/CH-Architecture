"""Use a packaged tool on an uninitialized legacy consumer, then gate a real pair of commits."""
import json
import subprocess
from xml.etree import ElementTree as ET


MODEL = """using System;
using System.Collections.Generic;
namespace Shop;
public interface IAggregateRoot {}
public interface IValueObject {}
public sealed class Price : IValueObject {}
public sealed class Stock : IAggregateRoot {
    public int Id { get; }
    public int Count { get; private set; }
    public void Receive() => Count++;
    public int Reset() { Count = 0; return DateTime.UtcNow.Day; }
}
public sealed class Shelf : IAggregateRoot {}
public static class Billing {
    public static int Day() => DateTime.UtcNow.Day;
    public static Guid Number() => Guid.NewGuid();
}
"""
EXTERNAL = """
public static class Export {
    public static void Append(List<int> output) => output.Add(42);
}
"""


def exercise(root, feed, demo=None):
    version = json.loads((feed / "manifest.json").read_bytes())["version"]
    app = root / "Legacy"
    app.mkdir()
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="product", value=str(feed.resolve()))
    ET.ElementTree(config).write(app / "NuGet.Config", encoding="utf-8")
    tool = root / "tools/ch-arch"

    def run(*args, code=0, cwd=app):
        result = subprocess.run(args, cwd=cwd, capture_output=True, text=True, timeout=300)
        assert result.returncode == code, (args, result.returncode, result.stdout[-1100:], result.stderr[-500:])
        return result.stdout

    run("dotnet", "tool", "install", "--tool-path", tool.parent, "CH.Architecture", "--version", version)
    project = app / "Shop.Domain.csproj"
    source = app / "Shop.cs"
    policy = app / "architecture.yaml"
    baseline = app / "architecture.baseline.json"
    project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
                       '</PropertyGroup></Project>')
    source.write_text(MODEL)
    # Preserve existing build customizations during both discovery and the normal gate.
    project.write_text(project.read_text().replace("</PropertyGroup>",
        "<CustomAfterMicrosoftCommonTargets>$(MSBuildProjectDirectory)/Legacy.targets</CustomAfterMicrosoftCommonTargets>"
        "</PropertyGroup>"))
    (app / "Legacy.targets").write_text('<Project><ItemGroup><Compile Remove="Excluded.cs" /></ItemGroup></Project>')
    (app / "Excluded.cs").write_text("#error This file must remain excluded")
    original = project.read_bytes()
    command = [tool, "adopt", "--project", project.name]

    def adopt(*args, code=1):
        report = json.loads(run(*command, "--format", "json", *args, code=code))
        assert report["operation"] == "adopt" and report["exit"] == code
        if code == 2:
            assert report["status"] == "check-failed" and "baseline" not in report
        else:
            assert report["schema"] == "ch.architecture/adoption/1"
        return report

    pin = app / "global.json"
    pin.write_text('{"sdk":{"version":"10.0.100","rollForward":"latestPatch"}}')
    initial = adopt()
    pin.unlink()
    assert initial["status"] == "block" and initial["covered"] == ["FC012", "FC012U"]
    assert initial["assessment"]["framework"] == "net10.0" and not initial["assessment"]["analyzerInstalled"]
    assert not initial["assessment"]["policyPresent"] and initial["assessment"]["profile"] == "strict"
    assert initial["baseline"]["pending"] == 5 and initial["baseline"]["approval"] is None
    assert initial["baseline"]["total"] == dict(existing=0, added=0, resolved=0)
    assert {"clock-read", "id-generation"} <= {g["category"] for g in initial["groups"]}
    entities = {t["type"]: t for t in initial["discovery"]["entities"]}
    assert entities["Shop.Stock"]["selectable"] and entities["Shop.Stock"]["rootStatus"] == "Candidate"
    assert "Shop.Billing" not in entities
    assert entities["Shop.Price"]["classification"] == "ValueObject"
    assert {t["type"] for t in entities.values() if t["selectable"]} == {"Shop.Stock", "Shop.Shelf"} and initial["impact"] is None
    adopt("--approve-baseline", "0" * 64, code=2)
    assert not policy.exists() and not baseline.exists() and project.read_bytes() == original
    print("Temporary strict scan with no project, policy or baseline edits passed", flush=True)

    run(tool, "init", "--template", "fcis", "--project", project.name)
    policy.write_text(policy.read_text() + "# ทีม </script><img src=x>\n", encoding="utf-8")
    configured = policy.read_bytes(), project.read_bytes()
    selection = ("--entity", "Shop.Stock")
    review = adopt(*selection)
    assert review["assessment"]["analyzerInstalled"] and review["baseline"]["approval"] is None
    proposal = review["discovery"]["proposal"]
    assert "pragmatic" in proposal["diff"] and not proposal["applied"]
    # Both policies judge one receipt. The active verdict stays Strict and every other finding keeps its severity.
    impact = review["impact"]
    assert review["exit"] == 1 and review["assessment"]["profile"] == "strict"
    assert impact["current"] == dict(profile="strict", status="block", exit=1, blocking=5, review=0, unresolved=0)
    assert impact["proposed"] == dict(profile="pragmatic", status="block", exit=1, blocking=3, review=2, unresolved=0)
    assert [(c["type"], c["current"]["rule"], c["proposed"]["rule"], c["proposed"]["severity"], c["current"]["subject"])
            for c in impact["changes"]] == [
        ("Shop.Stock", "FC012", "FC012M", "warning", "M:Shop.Stock.Receive"),
        ("Shop.Stock", "FC012", "FC012M", "warning", "M:Shop.Stock.Reset")]
    assert all("its own Shop.Stock instance" in c["reason"] for c in impact["changes"])
    assert impact["added"] == impact["removed"] == [] and impact["unchanged"] == 3
    # The clock read shares a line with an approved write. It must stay blocked and visible.
    assert impact["entities"] == [dict(type="Shop.Stock", toReview=2, removed=0,
        remaining=[dict(rule="FC012", severity="error", category="clock-read", count=1)])]
    page = run(*command, "--format", "html", *selection, code=1)
    visible = page.split('<script type="application/json"')[0]
    assert "Effect on this revision" in visible and "2 changed severity" in visible and "clock-read" in visible
    text = run(*command, *selection, "--entity", "Shop.Shelf", code=1)
    assert "proposed · pragmatic · block · 3 blocking · 2 review · 0 unresolved" in text and "Shop.Shelf · 0 to review" in text
    # With unresolved: block the reviewed writes still block, so the counts must say so.
    policy.write_bytes(configured[0].replace(b"unresolved: review", b"unresolved: block"))
    assert policy.read_bytes() != configured[0]
    strict = adopt(*selection)["impact"]
    assert strict["proposed"]["blocking"] == 5 and strict["entities"][0]["toReview"] == 0
    assert "still blocks" in strict["changes"][0]["reason"]
    # An earlier name without effect moves inside the policy file. That is no added or removed finding.
    policy.write_bytes(configured[0] + b"purity:\n  profile: pragmatic\n  entities:\n    - Shop.Ghost\n")
    ghost = adopt(*selection)["impact"]
    assert ghost["added"] == ghost["removed"] == [] and ghost["unchanged"] == 4, ghost
    policy.write_bytes(configured[0])
    assert not baseline.exists() and configured == (policy.read_bytes(), project.read_bytes())
    adopt(*selection, "--approve-baseline", "0" * 64, code=2)
    assert not baseline.exists() and configured == (policy.read_bytes(), project.read_bytes())
    run(tool, "discover", "--project", project.name, *selection, "--approve", proposal["approval"])
    assert policy.read_bytes() == proposal["after"].encode()
    preview = adopt()
    assert preview["assessment"]["profile"] == "pragmatic"
    assert any(g["rule"] == "FC012M" and g["severity"] == "warning" for g in preview["groups"])
    # The approved policy must produce exactly the previewed verdict.
    checked = json.loads(run(tool, "check", "--format", "json", code=1))
    counts = [sum(d["severity"] == s for d in checked["diagnostics"]) for s in ("error", "warning")]
    assert counts == [impact["proposed"]["blocking"], impact["proposed"]["review"]]
    assert preview["baseline"]["pending"] == 5 and not preview["baseline"]["written"]
    accept = ("--approve-baseline", preview["baseline"]["approval"])
    source.write_text(MODEL + "// inputs changed\n")
    adopt(*accept, code=2)
    source.write_text(MODEL)
    assert not baseline.exists()
    unchanged = policy.read_bytes()
    policy.write_bytes(unchanged + b"# updated\n")
    adopt(*accept, code=2)
    assert not baseline.exists()
    policy.write_bytes(unchanged)
    approved = adopt(*accept)
    assert approved["baseline"]["written"] and approved["baseline"]["pending"] == 0
    assert approved["baseline"]["total"] == dict(existing=5, added=0, resolved=0)
    frozen = baseline.read_bytes()
    adopt(*accept, code=2)
    assert baseline.read_bytes() == frozen
    assert json.loads(run(tool, "baseline", "diff", "--format", "json"))["total"] == dict(existing=5, added=0, resolved=0)
    print("Separate policy and snapshot approvals, stale source and replay refusal passed", flush=True)

    def git(*args):
        return run("git", *args).strip()

    git("init", "-q")
    git("config", "user.name", "Adoption tests")
    git("config", "user.email", "adoption@example.invalid")
    git("config", "core.autocrlf", "false")
    git("add", "NuGet.Config", "Legacy.targets", "Excluded.cs", project.name, policy.name, source.name, baseline.name)
    git("commit", "-qm", "Existing domain debt")
    base = git("rev-parse", "HEAD")
    source.write_text(MODEL.replace("Guid.NewGuid()", "Guid.Empty") + EXTERNAL)
    git("commit", "-qam", "Fix ID generation and introduce external write")
    comparison = adopt()
    assert comparison["baseline"]["mode"] == "compare" and comparison["baseline"]["approval"] is None
    assert comparison["baseline"]["total"] == dict(existing=4, added=1, resolved=1)
    assert comparison["baseline"]["total"] == json.loads(run(tool, "baseline", "diff", "--format", "json", code=1))["total"]
    markup = run(*command, "--format", "html", code=1)
    assert markup.isascii() and "<img" not in markup and markup.count("</script>") == 2
    assert json.loads(markup.split('id="report-data">')[1].split("</script>")[0]) == comparison
    if demo:
        demo.write_text(markup)
    gated = json.loads(run(tool, "gate", "--base", base, "--format", "json", code=1))
    assert gated["status"] == "block" and gated["gate"]["total"]["added"] == 1
    assert gated["diagnostics"][0]["id"] == "FC012"
    assert gated["diagnostics"][0]["guidance"]["category"] == "external-mutation"
    assert frozen == baseline.read_bytes() and policy.read_bytes() == proposal["after"].encode()
    assert not git("status", "--porcelain", "--untracked-files=no")
    print("Existing debt, resolution and new external mutation separated. Packaged gate blocked the new write", flush=True)

    adopt("--baseline", "../outside.json", code=2)
    adopt("--baseline", "alias.json", "--approve-baseline", accept[1], code=2)
    assert not (app / "alias.json").exists()
    # A comma inside one rule name must not impersonate two covered rules.
    malformed = json.loads(frozen)
    malformed.update(covered=[", ".join(malformed["covered"])], findings=[])
    baseline.write_text(json.dumps(malformed))
    assert "rule set" in adopt(code=2)["diagnostics"][0]["message"]
    baseline.write_text("{}")
    adopt(code=2)
    assert baseline.read_text() == "{}"

    # A custom target could change which sources compile during discovery. Even an approved
    # preview must agree with the ordinary baseline scan before a new file can be created.
    project.write_text(project.read_text().replace("</Project>", """
        <ItemGroup Condition="'$(ChDiscoveryDir)' != ''">
          <Compile Remove="OnlyForCheck.cs" />
        </ItemGroup>
        </Project>"""))
    (app / "OnlyForCheck.cs").write_text("class Hidden { public int Today => System.DateTime.UtcNow.Day; }")
    alternate = ("--baseline", "separate.json")
    conditional = adopt(*alternate)
    failed = adopt(*alternate, "--approve-baseline", conditional["baseline"]["approval"], code=2)
    assert "disagree" in failed["diagnostics"][0]["message"] and not (app / "separate.json").exists()
    # A file with no findings still changes the compilation the user reviewed.
    (app / "OnlyForCheck.cs").write_text("class Hidden { public int Days => 7; }")
    source.write_text("namespace Shop; public class Stock { }")
    clean = adopt(*alternate, code=0)
    assert clean["baseline"]["pending"] == 0
    failed = adopt(*alternate, "--approve-baseline", clean["baseline"]["approval"], code=2)
    assert "inputs disagree" in failed["diagnostics"][0]["message"] and not (app / "separate.json").exists()
    print("Refused divergent build inventories before writing the first baseline", flush=True)

    source.write_text("#pragma warning disable FC012U\nclass Stock { int Run(System.Func<int> f) => f(); }")
    issue = adopt(*alternate, code=2)["diagnostics"][0]
    assert issue["id"] == "AR006" and issue["file"] == source.name and issue["line"] == 2, issue
    assert "FC012U" in issue["message"] and not (app / "separate.json").exists()

    # The selected project has a free C# import slot. Its dependency uses that slot.
    graph = app / "Graph"
    lib = graph / "Lib"
    lib.mkdir(parents=True)
    (lib / "Lib.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net10.0</TargetFramework>
        <CustomAfterMicrosoftCSharpTargets>$(MSBuildProjectDirectory)/Lib.targets</CustomAfterMicrosoftCSharpTargets>
      </PropertyGroup>
    </Project>""")
    (lib / "Lib.targets").write_text('<Project><ItemGroup><Compile Remove="Excluded.cs" /></ItemGroup></Project>')
    (lib / "Excluded.cs").write_text("#error The referenced project's import was replaced")
    (lib / "Base.cs").write_text("public class BaseType { }")
    (graph / "Client.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
      <ItemGroup><Compile Remove="Lib/**/*.cs" /><ProjectReference Include="Lib/Lib.csproj" /></ItemGroup>
    </Project>""")
    (graph / "Client.cs").write_text("public class Client : BaseType { }")
    for operation in ("adopt", "discover"):
        # Client calls the constructor of a base class in Lib, whose source this scan does not read.
        code = 3 if operation == "adopt" else 0
        doc = json.loads(run(tool, operation, "--project", "Client.csproj", "--format", "json", cwd=graph, code=code))
        if operation == "adopt":
            assert "Outside analyzed source: BaseType.BaseType()" in json.dumps(doc), doc
            assert doc["assessment"]["references"] == ["Lib/Lib.csproj"]
            doc = doc["discovery"]
        assert [entity["type"] for entity in doc["entities"]] == ["Client"]
    print("Source diagnostic locations and referenced project imports preserved", flush=True)
