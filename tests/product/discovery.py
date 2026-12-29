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

# Every owner keeps one new child in a private list, unless its comment says why not.
OWNERSHIP = """using System;
using System.Collections.Generic;
using System.Linq;
namespace Shop.Owned;
public static class Archive { static object last; public static void Keep(object item) => last = item; }
public sealed class Visit {
    private readonly List<Note> notes = new();
    private readonly List<string> tags = new();
    public IReadOnlyList<Note> Notes => notes;
    public void Tag(string tag) => tags.Add(tag);
    public Note Write(string text) { var note = Note.Create(text); notes.Add(note); note.Trim(); return note; }
    public void Edit(Note note) {
        notes.Remove(note); notes.RemoveAll(n => n.Text == ""); notes.Sort();
        foreach (var item in notes) item.Trim();
        if (notes.Any(n => n.Text == "x") && notes.Count > 1) notes[0].Trim();
        var first = notes[0];
        notes.Clear();
    }
}
public sealed class Note {
    public string Text { get; private init; } = "";
    int size;
    public void Trim() => size = Text.Length;
    internal static Note Create(string text) {
        if (text.Length == 0) throw new ArgumentException("empty");
        return new Note { Text = text };
    }
}
public sealed class Referral {
    private readonly List<Step> steps = [];
    public void Refer(string to) => Append(new Step { Target = to });
    public void Recall() => Append(new Step { Target = "origin" });
    void Append(Step step) => steps.Add(step);
}
public sealed class Step { public string Target { get; init; } = ""; }
public sealed class Bill {
    private readonly List<Charge> charges = new();
    public static Bill Create(decimal[] amounts) {
        var bill = new Bill();
        foreach (var amount in amounts) bill.charges.Insert(0, Charge.Create(amount));
        return bill;
    }
}
public sealed class Charge { public decimal Amount { get; init; } internal static Charge Create(decimal amount) => new() { Amount = amount }; }
public sealed class Roster { // supplied by the caller
    private readonly List<Shift> shifts = new();
    public void Assign(Shift shift) => shifts.Add(shift);
}
public sealed class Shift {}
public sealed class Plan { // retained by another object
    private readonly List<Exercise> exercises = new();
    public void Prescribe() { var item = new Exercise(); Archive.Keep(item); exercises.Add(item); }
}
public sealed class Exercise {}
public sealed class Desk { // reassigned local
    private readonly List<Drawer> drawers = new();
    public void Fit(Drawer spare) { var drawer = new Drawer(); drawer = spare; drawers.Add(drawer); }
}
public sealed class Drawer {}
public sealed class Album { // the factory can return a cached instance
    private readonly List<Photo> photos = new();
    public void Take(bool blank) => photos.Add(Photo.Create(blank));
}
public sealed class Photo { static readonly Photo Blank = new(); public static Photo Create(bool blank) { if (blank) return Blank; return new Photo(); } }
public sealed class Menu { // a helper also receives a borrowed child
    private readonly List<Dish> dishes = new();
    public void New() => Put(new Dish());
    public void Copy(Dish dish) => Put(dish);
    void Put(Dish dish) => dishes.Add(dish);
}
public sealed class Dish {}
public sealed class Queue { // a method group can receive anything
    private readonly List<Slot> slots = new();
    public void New() => Put(new Slot());
    public void All(List<Slot> other) => other.ForEach(Put);
    void Put(Slot slot) => slots.Add(slot);
}
public sealed class Slot {}
public sealed class Shelf { // a slot is replaced
    private readonly List<Book> books = new();
    public void New() => books.Add(new Book());
    public void Swap(Book book) => books[0] = book;
}
public sealed class Book {}
public sealed class Crate { // the list is replaced and aliased
    private readonly List<Bottle> bottles = new();
    public Crate(List<Bottle> given) => bottles = given;
    public void New() => bottles.Add(new Bottle());
}
public sealed class Bottle {}
public sealed class Fleet { // an alias receives a borrowed child
    private readonly List<Truck> trucks = new();
    public void New() => trucks.Add(new Truck());
    public void Join(Truck truck) { IList<Truck> alias = trucks; alias.Add(truck); }
}
public sealed class Truck {}
public sealed class Choir { // AddRange can store borrowed elements
    private readonly List<Singer> singers = new();
    public void New() => singers.Add(new Singer());
    public void Merge(IEnumerable<Singer> others) => singers.AddRange(others);
}
public sealed class Singer {}
public sealed class Silent { private readonly List<Echo> echoes = new(); }
public sealed class Echo {}
public sealed class Publisher { // the child hands itself out
    private readonly List<Post> posts = new();
    public void New() { var post = new Post(); post.Publish(); posts.Add(post); }
}
public sealed class Post { public void Publish() => Archive.Keep(this); }
public sealed class Batch1 { // the local is new on each call of the lambda, and the guard keeps nothing
    private readonly List<Item1> pieces = new();
    public void New(List<int> xs) => xs.ForEach(x => { var item = new Item1(); ArgumentNullException.ThrowIfNull(item); pieces?.Add(item); });
}
public sealed class Item1 {}
public sealed class Bag : System.Collections.IEnumerable { // a collection initializer calls Add
    private readonly List<Pebble> pebbles = new();
    void Add(Pebble pebble) => pebbles.Add(pebble);
    public void New() => Add(new Pebble());
    public static Bag Of(Pebble shared) => new Bag { shared };
    public System.Collections.IEnumerator GetEnumerator() => pebbles.GetEnumerator();
}
public sealed class Pebble {}
public sealed class Late { // a dynamic argument picks the overload at run time
    private readonly List<Guest> guests = new();
    public void New() => Put(new Guest());
    public void Any(dynamic guest) => Put(guest);
    void Put(Guest guest) => guests.Add(guest);
    void Put(string name) {}
}
public sealed class Guest {}
public sealed class Query { // the query adds one child for each row
    private readonly List<Hit> hits = new();
    bool Put(Hit hit) { hits.Add(hit); return true; }
    public int New(int[] xs) { var hit = new Hit(); return (from x in xs where Put(hit) select x).Count(); }
}
public sealed class Hit {}
public sealed class Lazy1 { // each enumeration adds the same child
    private readonly List<Frame> frames = new();
    IEnumerable<int> Put(Frame frame) { frames.Add(frame); yield return 1; }
    public IEnumerable<int> New() => Put(new Frame());
}
public sealed class Frame {}
public static class Extensions {
    extension(Badge badge) { public void Hold() => Archive.Keep(badge); }
    extension(List<Coin> coins) { public void Push(Coin coin) => coins.Add(coin); public void Insert() {} }
}
public sealed class Lapel { // an extension member keeps the child
    private readonly List<Badge> badges = new();
    public void New() { var badge = new Badge(); badge.Hold(); badges.Add(badge); }
}
public sealed class Badge {}
public sealed class Purse { // an extension member receives the list
    private readonly List<Coin> coins = new();
    public void New() => coins.Add(new Coin());
    public void Take(Coin coin) { coins.Push(coin); coins.Insert(); }
}
public sealed class Coin {}
public sealed class Board { // the partial property shares the child
    private readonly List<Card> cards = new();
    public void New() { var card = new Card(); card.Name = "x"; cards.Add(card); }
}
public sealed partial class Card { public partial string Name { get; set; } }
public sealed partial class Card { string name = ""; public partial string Name { get => name; set { name = value; Archive.Keep(this); } } }
public sealed class Meter { // the operator returns a shared instance
    private readonly List<Dial> dials = new();
    public void New() => dials.Add(new Dial());
    public void Turn() => dials[0]++;
}
public sealed class Dial { static readonly Dial One = new(); public static Dial operator ++(Dial dial) => One; }
public sealed class Tray { // the helper returns the child to code that keeps it
    private readonly List<Cup> cups = new();
    Cup Put(Cup cup) { cups.Add(cup); return cup; }
    public void New() => Archive.Keep(Put(new Cup()));
}
public sealed class Cup {}
public sealed class Rack { // the initializer runs a setter that shares the child
    private readonly List<Hat> hats = new();
    public void New() => hats.Add(new Hat { Size = 1 });
}
public sealed class Hat { public int Size { init => Archive.Keep(this); } }
public sealed record Folder { // a with expression shares the list
    private readonly List<Page> pages = new();
    public void New() => pages.Add(new Page());
}
public sealed class Page {}
public sealed class Shop1 { // guards, a lambda that reads a value, an instance factory and virtual properties keep nothing
    private readonly List<Sku> skus = new();
    public void New(string code) {
        var sku = Make(code);
        if (skus.Any(s => s.Code == sku.Code) || skus is { Count: > 9 }) throw new Exception(nameof(Put) + nameof(skus));
        Put(sku);
        lock (skus) Put(new Sku { Code = code });
    }
    void Put(Sku sku) {
        ArgumentNullException.ThrowIfNull(sku, nameof(sku));
        if (sku == null || sku is null) throw new ArgumentNullException(nameof(sku));
        skus.Add(sku);
    }
    private Sku Make(string code) => new Sku { Code = code };
}
public class Sku { public virtual string Code { get; set; } }
public sealed class Chain { // a private method returns the child to code that keeps it
    private readonly List<Link1> links = new();
    Link1 Put(Link1 link) { links.Add(link); return link; }
    Link1 Mid() => Put(new Link1());
    public void New() => Archive.Keep(Mid());
}
public sealed class Link1 {}
public sealed class Loom { // a private method creates, adds and returns the child to code that keeps it
    private readonly List<Thread1> threads = new();
    private Thread1 Make() { var thread = new Thread1(); threads.Add(thread); return thread; }
    public void New() => Archive.Keep(Make());
}
public sealed class Thread1 {}
public sealed class Wall { // the override inherits the setter that shares the child
    private readonly List<Brick> bricks = new();
    public void New() => bricks.Add(new Brick { Name = "x" });
}
public class Block1 { public virtual string Name { get => ""; set => Archive.Keep(this); } }
public sealed class Brick : Block1 { public override string Name { get => "brick"; } }
public sealed class Json { public object Read(dynamic body) => body.charges; }
public sealed class Feed { // a lambda returns the child to code that keeps it
    private readonly List<Entry1> entries1 = new();
    Entry1 Put(Entry1 entry) { entries1.Add(entry); return entry; }
    public void New(int[] xs) => Archive.Keep(xs.Select(x => Put(new Entry1())).ToList());
}
public sealed class Entry1 {}
public sealed class Hook { // the lambda captures the child itself
    private readonly List<Pin> pins = new();
    public void New() { var pin = new Pin(); Func<Pin> late = () => pin; Archive.Keep(late); pins.Add(pin); }
}
public sealed class Pin {}
public sealed class Deck { // the partial initializer and the collection initializer share the child
    private readonly List<Tile> tiles = new();
    public void New() => tiles.Add(new Tile { Name = "x" });
}
public sealed partial class Tile { public partial string Name { get; init; } }
public sealed partial class Tile { string name = ""; public partial string Name { get => name; init { name = value; Archive.Keep(this); } } }
public sealed class Drum {
    private readonly List<Beat> beats = new();
    public void New() => beats.Add(new Beat { 1 });
}
public sealed class Beat : System.Collections.IEnumerable {
    public void Add(int x) => Archive.Keep(this);
    public System.Collections.IEnumerator GetEnumerator() => null;
}
public sealed class Ghost { // dynamic reaches the list of another owner
    private readonly List<Mist> mists = new();
    public void New() => mists.Add(new Mist());
    public void Any(Mist mist) { dynamic me = this; me.mists.Add(mist); }
}
public sealed class Mist {}
public sealed class Outer {
    private readonly List<Inner> inners = new();
    private readonly List<object> anything = new();
    public void New(object other) { inners.Add(new Inner()); anything.Add(other); }
    public sealed class Inner {}
}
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
    (root / "Shop.Domain/Ownership.cs").write_text(OWNERSHIP)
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
    assert "More than one type" in reasons["Shop.Shared"] and "Unresolved ownership of Shop.Basket.entries." in reasons["Shop.Entry"]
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
    owned = {e["owner"].removeprefix("Shop.Owned."): e for e in report["ownership"] if e["owner"].startswith("Shop.Owned.")}
    assert {name for name, e in owned.items() if e["status"] == "ChildCandidate"} == {"Visit", "Referral", "Bill", "Batch1", "Shop1"}
    assert not any(owned[name]["reasons"] for name in ("Visit", "Referral", "Bill", "Batch1", "Shop1"))
    # A list of strings holds values, so it is no ownership relationship.
    assert not any(e["field"] == "tags" for e in report["ownership"])
    kinds = {name: {f["kind"] for f in e["evidence"]} for name, e in owned.items()}
    assert {"factory", "allocation", "returned", "insert", "read-only-use"} <= kinds["Visit"]
    assert sum(f["kind"] == "allocation" for f in owned["Referral"]["evidence"]) == 2 and "populate" in kinds["Bill"]
    for name, reason in {
        "Roster": "A caller supplies the element.", "Plan": "Another reference may keep the new element.",
        "Desk": "The origin of an added element is unknown.", "Album": "The origin of an added element is unknown.",
        "Menu": "A caller supplies the element.", "Queue": "The origin of an added element is unknown.",
        "Shelf": "The list is replaced, aliased or handed to other code.",
        "Crate": "The list is replaced, aliased or handed to other code.",
        "Fleet": "The list is replaced, aliased or handed to other code.",
        "Choir": "The origin of an added element is unknown.", "Silent": "No insertion was observed.",
        "Bag": "A caller supplies the element.", "Late": "The origin of an added element is unknown.",
        "Query": "The origin of an added element is unknown.", "Lazy1": "One element can be added more than once.",
        "Lapel": "Another reference may keep the new element.", "Board": "Another reference may keep the new element.",
        "Purse": "The list is replaced, aliased or handed to other code.",
        "Meter": "The list is replaced, aliased or handed to other code.",
        "Chain": "Another reference may keep the new element.", "Feed": "Another reference may keep the new element.",
        "Hook": "Another reference may keep the new element.", "Deck": "Another reference may keep the new element.",
        "Loom": "Another reference may keep the new element.", "Wall": "Another reference may keep the new element.",
        "Drum": "Another reference may keep the new element.",
        "Ghost": "The list is replaced, aliased or handed to other code.",
        "Tray": "Another reference may keep the new element.", "Rack": "Another reference may keep the new element.",
        "Folder": "The list does not start as a new empty list that only this owner holds.",
        "Publisher": "Another reference may keep the new element."}.items():
        assert owned[name]["reasons"] == [reason], (name, owned[name])
    assert graph["inners"]["reasons"] == ["Discovery does not review this kind of element type."]
    assert graph["anything"]["status"] == "Unresolved"
    assert graph["parts"]["reasons"] == ["One element can be added more than once."]
    assert graph["shared"]["reasons"][0] == "More than one list holds this type."
    assert "The element type is outside the analyzed project." in graph["foreign"]["reasons"]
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
    # A project may turn unresolved findings into build errors. The evidence is still complete.
    configured = csproj.read_text()
    csproj.write_text(configured.replace("</PropertyGroup>", "<WarningsAsErrors>FC012U</WarningsAsErrors></PropertyGroup>", 1))
    assert discover()["entities"]
    csproj.write_text(configured)
    broken = root / "Shop.Domain/Broken.cs"
    broken.write_text("class Broken : UnknownBase {}")
    assert discover(*apply, code=2)["code"] == "DISC001" and policy.read_bytes() == proposal["after"].encode()
    print("Stale approval, atomic apply, selective pragmatic review and broken build passed", flush=True)
