"""Exercise the installed CLI and its compiler extension without any research checkout."""
import json
from pathlib import Path
import subprocess
from xml.etree import ElementTree as ET

MODEL = """extern alias other;
using System.Collections.Generic;
namespace Shop;
public interface IAggregateRoot {}
public interface IValueObject {}
public sealed class Money : IValueObject {}
public sealed class Maybe { public int Id { get; } }
public sealed class Order : IAggregateRoot {
    public int Id { get; }
    private readonly List<Line> lines = new();
    public IReadOnlyList<Line> Lines => lines.AsReadOnly();
    public void Add() {
        var line = Line.Create();
        this.lines.Add(line);
    }
}
public sealed class Line {
    public int Id { get; }
    public static Line Create() => new();
}
public sealed class Stock {
    public int Id { get; }
    public int Count { get; private set; }
    public void Receive() => Count++;
    public void Ship() => Count--;
}
public sealed class Payment : Contracts.Base<int> {}
public sealed class Invoice : Contracts.IIndirect {}
public sealed class Note : Contracts.Base<int, int> {}
public sealed class Ambiguous : Contracts.IShared {}
public sealed class Cart : IAggregateRoot {
    private readonly List<Item> items = new();
    public void Add() => items.Add(new Item());
}
public sealed class Item : IAggregateRoot {}
public interface IRepository { void Save(Item item); }
public sealed class Basket {
    private readonly List<Entry> entries = new();
    public void Add(Entry entry) => entries.Add(entry);
}
public sealed class Entry { public int Id { get; } }
public sealed class Ledger {
    public int Id { get; }
    private int balance;
    public void Post() => balance++;
}
public interface ILedgers { void Save(Ledger ledger); }
public sealed class Shared {}
public sealed class Left {
    private readonly List<Shared> shared = new();
    public void Add() => shared.Add(new Shared());
}
public sealed class Right {
    private readonly List<Shared> shared = new();
    public void Add() => shared.Add(new Shared());
}
public sealed class External { public int Id { get; } }
public sealed class ForeignOwner {
    private readonly List<other::Shop.External> foreign = new();
    public void Add() => foreign.Add(new other::Shop.External());
}
public sealed class Node {
    public int Id { get; }
    private readonly List<Node> nodes = new();
    public void Add() => nodes.Add(new Node());
}
public sealed class Parent {
    public int Id { get; }
    private readonly List<Child> children = new();
    public void Add() => children.Add(new Child());
}
public sealed class Child {
    public int Id { get; }
    private readonly List<Parent> parents = new();
    public void Add() => parents.Add(new Parent());
}
public sealed class Batch {
    private readonly List<Part> parts = new();
    public void Add() {
        var part = new Part();
        for (int i = 0; i < 2; i++) parts.Add(part);
    }
}
public sealed class Part { public int Id { get; } }
public sealed class AssemblyLine {
    private readonly List<Component> components = new();
    public void Add() {
        for (int i = 0; i < 2; i++) { var component = new Component(); components.Add(component); }
    }
}
public sealed class Component { public int Id { get; } }
public sealed class Container {
    private readonly List<Content> contents = new();
    public void Add() => contents.Add(new Content());
    public static List<Content> Expose(Container container) => container?.contents;
}
public sealed class Content { public int Id { get; } }
"""

# Each class isolates one kind of lifecycle evidence. Only an I...Repository contract may use a name as common as Add.
LIFECYCLE = """using System.Collections.Generic;
using System.Threading.Tasks;
namespace Shop.Lifecycle;
public sealed class Visit { public int Id { get; } public bool Closed { get; private set; } public void Close() => Closed = true; }
public interface IVisitRepository { Task AddAsync(Visit visit, int token); }
public sealed class Bill { public int Id { get; } public bool Paid { get; private set; } public void Pay() => Paid = true; }
public interface IBillRepository { void Add(Bill bill); Task SaveAsync(Bill bill); void Save(Bill bill); }
public sealed class Job { public int Id { get; } public bool Done { get; private set; } public void Finish() => Done = true; }
public interface IJobQueue { void Add(Job job); Task AddAsync(Job job); Task SaveAsync(Job job); }
public interface Repository { void Add(Job job); }
public sealed class JobRepository { public void Add(Job job) {} }
public interface IRemoverRepository { void Remove(Job job); void Add(int count, Job job); }
public sealed class Still { public int Id { get; } }
public interface IStillRepository { void Add(Still still); }
public sealed class Form : IAggregateRoot {
    public int Id { get; }
    private readonly List<Answer> answers = new();
    public void Reply() => answers.Add(new Answer());
}
public sealed class Answer { public int Id { get; } public bool Final { get; private set; } public void Lock() => Final = true; }
public interface IAnswerRepository { Task SaveAsync(Answer answer); }
public sealed class AccessLog : IAggregateRoot {}
public abstract class Keyed<T> { public T Id { get; protected set; } }
public sealed class Ticket : Keyed<int> { public bool Open { get; private set; } public void Close() => Open = false; }
public interface ITicketRepository { void Add(Ticket ticket); }
public interface IStore<T> { Task AddAsync(T item); }
public sealed class Parcel { public int Id { get; } public bool Sent { get; private set; } public void Send() => Sent = true; }
public partial interface IParcelRepository : IStore<Parcel> {}
public partial interface IParcelRepository {}
public sealed class MemoryParcels : IParcelRepository {
    private readonly List<Parcel> parcels = new();
    public Task AddAsync(Parcel item) { parcels.Add(item); return Task.CompletedTask; }
}
public interface IDraftHolder { void Save(Draft draft); }
public sealed class Document : IAggregateRoot, IDraftHolder {
    private readonly List<Draft> drafts = new();
    public void Save(Draft draft) => drafts.Add(new Draft());
}
public sealed class Draft { public int Id { get; } public bool Sent { get; private set; } public void Send() => Sent = true; }
public interface IRepository<T> { void Add(T item); }
public sealed class Trip { public int Id { get; } public bool Over { get; private set; } public void End() => Over = true; }
public sealed class TripStore : IRepository<Trip> {
    private readonly List<Trip> trips = new();
    public void Add(Trip item) => trips.Add(item);
}
public sealed class สินค้า { public int Id { get; } }
public interface Iสินค้าRepository { void Add(in สินค้า item); }
public sealed class Loose { public int Id { get; } }
public interface ILooseRepository { private void Add(Loose loose) {} }
public interface IOutRepository { void Add(out Loose loose); }
public interface InventoryRepository { void Add(Loose loose); }
public abstract class Counted { public int Id { get; } public int Total { get; private set; } public void Count() => Total++; }
public sealed class Tally : Counted {}
public interface ITallyRepository { void Add(Tally tally); }
public sealed class Branch {
    public int Id { get; }
    private readonly List<Branch> branches = new();
    public void Grow() => branches.Add(new Branch());
}
public interface IBranchRepository { void Add(Branch branch); }
public sealed class Price : IValueObject { public int Id { get; } public int Total { get; private set; } public void Raise() => Total++; }
public interface IPriceRepository { void Add(Price price); }
"""

SETTINGS = """ddd:
  aggregateRoots:
    interfaces:
      - Contracts.IRoot
      - type: Contracts.IShared
        assembly: Contracts
    baseClasses: ['Contracts.Base<>']
"""


def exercise(root, feed, demo=None):
    feed = feed.resolve()
    version = json.loads((feed / "manifest.json").read_bytes())["version"]
    sources = ET.Element("packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="local", value=str(feed))
    config = ET.Element("configuration")
    config.append(sources)
    ET.ElementTree(config).write(root / "NuGet.Config", encoding="utf-8")
    subprocess.run(["dotnet", "tool", "install", "--tool-path", "tools", "CH.Architecture",
                    "--version", version], cwd=root, timeout=120, check=True)
    tool = root / "tools/ch-arch"
    project = "Shop.Domain/Shop.Domain.csproj"
    policy = root / "architecture.yaml"

    def cli(*args, code=0):
        result = subprocess.run([tool, *args], cwd=root, capture_output=True, text=True, timeout=180)
        assert result.returncode == code, (args, result.returncode, result.stdout[-850:], result.stderr[-500:])
        return result.stdout

    def discover(*args, code=0):
        result = json.loads(cli("discover", "--project", project, "--format", "json", *args, code=code))
        assert result["exit"] == code
        return result

    def check():
        return json.loads(cli("check", "--format", "json", code=1))

    def types(result):
        return {t["type"]: t for t in result["entities"]}

    def create(name, source, references=""):
        folder = root / name
        folder.mkdir()
        (folder / (name + ".csproj")).write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
            '</PropertyGroup><ItemGroup>' + references + '</ItemGroup></Project>')
        (folder / "Model.cs").write_text(source)

    create("Contracts", """namespace Contracts;
public interface IRoot {}
public interface IIndirect : IRoot {}
public interface IShared {}
public abstract class Base<T> {}
public abstract class Base<T,U> {}
""")
    # Extern alias permits two marker definitions and two unrelated Shop.External types.
    create("Other", "namespace Contracts { public interface IShared {} } namespace Shop { public class External {} }")
    create("Shop.Domain", MODEL, '<ProjectReference Include="../Contracts/Contracts.csproj"/>'
           '<ProjectReference Include="../Other/Other.csproj" Aliases="other"/>')
    (root / "Shop.Domain/Lifecycle.cs").write_text(LIFECYCLE, encoding="utf-8")
    csproj = root / project
    original = csproj.read_bytes()
    # The compiler extension must work with both supported SDKs in the release job.
    pin = root / "global.json"
    pin.write_text('{"sdk":{"version":"10.0.100","rollForward":"latestPatch"}}')
    report = discover()
    pin.unlink()
    assert report["schema"] == "ch.architecture/discovery/1"
    assert not policy.exists() and csproj.read_bytes() == original and report["proposal"] is None
    rows = types(report)
    assert rows["Shop.Order"]["rootStatus"] == "Candidate" and rows["Shop.Stock"]["score"] == 3
    assert rows["Shop.Maybe"]["classification"] == "Uncertain" and not rows["Shop.Maybe"]["selectable"]
    assert rows["Shop.Money"]["classification"] == "ValueObject" and not rows["Shop.Money"]["selectable"]
    assert rows["Shop.Item"]["rootStatus"] == "Conflict" and not rows["Shop.Item"]["selectable"]
    assert rows["Shop.Payment"]["rootStatus"] == "Uncertain" and rows["Shop.Line"]["owners"] == ["Shop.Order"]
    assert rows["Shop.Ledger"]["rootStatus"] == "Inferred"
    assert rows["Shop.Shared"]["rootStatus"] == "Conflict" and rows["Shop.Shared"]["owners"] == ["Shop.Left", "Shop.Right"]
    assert rows["Shop.Entry"]["classification"] == "Review"
    graph = {e["field"]: e for e in report["ownership"]}
    assert graph["entries"]["status"] == "Unresolved" and graph["lines"]["status"] == "ChildCandidate"
    assert graph["foreign"]["child"] == "Other::Shop.External" and not rows["Shop.External"]["owners"]
    assert rows["Shop.External"]["score"] == 2 and rows["Shop.External"]["classification"] == "Uncertain"
    for name in ("Node", "Parent", "Child", "Part", "Cart"):
        row = rows["Shop." + name]
        assert row["classification"] == "Review" and not row["selectable"], row
    for field in ("nodes", "children", "parents"):
        assert graph[field]["status"] == "Unresolved" and any(
            f["kind"] == "ownership-cycle" for f in graph[field]["evidence"]), graph[field]
    assert graph["parts"]["status"] == graph["items"]["status"] == "Unresolved"
    assert graph["components"]["status"] == "ChildCandidate" and rows["Shop.Component"]["selectable"]
    assert graph["contents"]["status"] == "Unresolved" and not rows["Shop.Content"]["selectable"]
    assert any(f["kind"] == "ownership-conflict" for f in graph["items"]["evidence"])
    assert {"allocation", "insert", "factory", "read-only-view"} <= {f["kind"] for f in graph["lines"]["evidence"]}
    assert all(f["site"]["file"] == "Shop.Domain/Model.cs" for f in graph["lines"]["evidence"])
    # Repository contracts support roots and child conflicts. Every kind of evidence stays visible by itself.
    def life(name):
        row = rows["Shop.Lifecycle." + name]
        return row["rootStatus"], row["score"], {f["kind"] for f in row["evidence"]} - {"concrete"}
    assert life("Visit") == ("Inferred", 4, {"identity", "transition", "repository"})
    assert life("Bill") == ("Inferred", 4, {"identity", "transition", "repository", "contract"})
    assert life("Job") == ("Uncertain", 3, {"identity", "transition"})
    assert life("Still") == ("Uncertain", 3, {"identity", "repository"})
    assert life("Ticket") == ("Inferred", 4, {"identity", "transition", "repository", "inherits"})
    assert life("AccessLog") == ("Candidate", 3, {"convention"})
    assert life("Answer")[0] == "Conflict" and not rows["Shop.Lifecycle.Answer"]["selectable"]
    reasons = {name: " ".join(row["reasons"]) for name, row in rows.items()}
    assert "saved on its own" in reasons["Shop.Lifecycle.Answer"] and "own root marker" in reasons["Shop.Item"]
    assert "More than one type" in reasons["Shop.Shared"] and "unresolved" in reasons["Shop.Entry"]
    assert reasons["Shop.Lifecycle.AccessLog"] == ("A conventional marker identifies it. "
        "Not observed: identity, own state transition, save or repository contract.")
    assert reasons["Shop.Lifecycle.Job"] == "Observed identity, own state transition. Not observed: save or repository contract."
    # An inherited generic contract names the type. The class behind it is storage and owns nothing.
    assert life("Parcel") == ("Inferred", 4, {"identity", "transition", "repository"})
    assert sum(f["kind"] == "repository" for f in rows["Shop.Lifecycle.Parcel"]["evidence"]) == 1
    assert not any(e["field"] == "parcels" for e in report["ownership"])
    assert life("MemoryParcels")[2] == life("TripStore")[2] == {"storage"}
    assert life("Trip") == ("Inferred", 4, {"identity", "transition", "repository"})
    assert life("สินค้า") == ("Uncertain", 3, {"identity", "repository"})
    # A marked aggregate stays an owner even when it implements a save contract for its own child.
    assert graph["drafts"]["status"] == "Unresolved" and life("Draft")[0] == "Conflict"
    assert not rows["Shop.Lifecycle.Draft"]["selectable"] and not rows["Shop.Lifecycle.Document"]["selectable"]
    assert life("Loose") == ("Uncertain", 2, {"identity"})
    assert life("Tally")[0] == "Uncertain" and "Not observed: own state transition" in reasons["Shop.Lifecycle.Tally"]
    branch = rows["Shop.Lifecycle.Branch"]
    assert branch["rootStatus"] == "Uncertain" and not branch["selectable"] and "Another type" not in " ".join(branch["reasons"])
    price = rows["Shop.Lifecycle.Price"]
    assert price["classification"] == "Review" and "value object marker" in reasons["Shop.Lifecycle.Price"]
    assert any(f["kind"] == "inherits" and f["detail"] == "Contracts::Contracts.Base<int>"
               for f in rows["Shop.Payment"]["evidence"])
    assert report["scope"] == {"analyzed": [project], "notAnalyzed": ["Contracts/Contracts.csproj", "Other/Other.csproj"]}
    assert not any(name.startswith("Contracts") for name in rows)
    print("Zero configuration, factory ownership, conflicts and scoring passed", flush=True)

    cli("init", "--template", "fcis", "--project", project)
    base = policy.read_text()
    before = check()
    assert before["status"] == "block" and any(d["id"] == "FC012" for d in before["diagnostics"])
    policy.write_text(base + SETTINGS.replace("type: Contracts.IShared\n        assembly: Contracts",
                                              "Contracts.IShared\n      - Missing.IRoot"))
    ambiguous = discover()
    assert [m["status"] for m in ambiguous["markers"]] == ["resolved", "ambiguous", "missing", "resolved"]
    assert not any(t["selectable"] for t in ambiguous["entities"])
    assert discover("--entity", "Shop.Stock", code=2)["code"] == "DISC002"
    assert types(ambiguous)["Shop.Ambiguous"]["rootStatus"] == "Uncertain"
    policy.write_text(base + SETTINGS.replace("Contracts.Base<>", "Contracts.Base<int>"))
    assert discover(code=2)["code"] == "SPEC004"

    original = ("\ufeff# ทีม </script><img src=x>\n" + base + SETTINGS + "purity:\n  profile: strict # retained\n").replace("\n", "\r\n")
    policy.write_bytes(original.encode())
    select = ("--entity", "Shop.Stock")
    preview = discover(*select)
    rows = types(preview)
    for name in ("Payment", "Invoice", "Ambiguous"):
        assert rows["Shop." + name]["rootStatus"] == "Declared"
    assert rows["Shop.Note"]["rootStatus"] == "Uncertain"
    proposal = preview["proposal"]
    assert proposal["before"] == original and not proposal["applied"] and "+  entities:" in proposal["diff"]
    assert "# retained\r\n" in proposal["after"] and "profile: pragmatic" in proposal["after"]
    assert discover(*select, "--entity", "Shop.Item", code=2)["code"] == "DISC002"
    assert discover("--entity", "Shop.Money", code=2)["code"] == "DISC002"
    assert policy.read_bytes() == original.encode()
    markup = cli("discover", "--project", project, *select, "--format", "html")
    visible = markup.split('<script type="application/json"')[0]
    assert "Referenced but not analyzed <code>Contracts/Contracts.csproj, Other/Other.csproj" in visible
    assert "it is saved on its own." in visible
    text = cli("discover", "--project", project)
    assert "Not analyzed Contracts/Contracts.csproj, Other/Other.csproj" in text and "it is saved on its own." in text
    assert markup.isascii() and "<img" not in markup and markup.count("</script>") == 2
    assert json.loads(markup.split('id="report-data">')[1].split("</script>")[0]) == preview
    if demo:
        demo.write_text(markup)
    assert check()["diagnostics"] == before["diagnostics"]
    print("Marker identity, exact preview, JSON/HTML parity and unchanged Strict checks passed", flush=True)

    apply = (*select, "--approve", proposal["approval"])
    policy.write_bytes(original.encode() + b"# new comment\r\n")
    assert discover(*apply, code=2)["code"] == "DISC003" and policy.read_bytes().endswith(b"# new comment\r\n")
    policy.write_bytes(original.encode())
    # Same member, source span and evidence kind, different state change.
    source = root / "Shop.Domain/Model.cs"
    source.write_text(MODEL.replace("Count++", "Count--"))
    assert discover(*apply, code=2)["code"] == "DISC003" and policy.read_bytes() == original.encode()
    source.write_text(MODEL)
    assert discover(*apply)["proposal"]["applied"]
    assert policy.read_bytes() == proposal["after"].encode()
    cli("validate")
    updated = check()
    assert any(d.get("selfType") == "Shop.Stock" and d["id"] == "FC012M" and d["severity"] == "warning" for d in updated["diagnostics"])
    assert any(d["severity"] == "error" for d in updated["diagnostics"])
    assert discover("--entity", "Shop.Order")["proposal"]["after"].count("Shop.Stock") == 1
    broken = root / "Shop.Domain/Broken.cs"
    broken.write_text("class Broken : UnknownBase {}")
    assert discover(*apply, code=2)["code"] == "DISC001" and policy.read_bytes() == proposal["after"].encode()
    print("Stale approval, atomic apply, selective pragmatic review and broken build passed", flush=True)
