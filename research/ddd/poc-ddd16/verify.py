"""Run the detectors on the synthetic model and compare the counts with the recorded baseline."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from score import score

HERE = Path(__file__).resolve().parent
DLL = HERE / "bin/Release/net10.0/Ddd16.dll"
IMPORTS = ["System", "System.Collections.Generic", "System.Linq", "System.Threading", "System.Threading.Tasks"]


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


# Each edit removes one part of the proof, so the edge must return to Unresolved.
BROKEN = [
    ("Visit", "notes.Add(note);", "Archive.Keep(note); notes.Add(note);"),
    ("Visit", "notes.Add(note);", "notes.Add(note); Last = note;"),
    ("Visit", "notes.Add(note);", "notes.Add(note); note.Publish();"),
    ("Visit", "notes.Add(note);", "notes.Add(note); note.Later();"),
    ("Visit", "notes.Add(note);", "notes.Add(note); note = Note.Create(text);"),
    ("Visit", "notes.Add(note);", "Func<Note> later = () => note; notes.Add(note);"),
    ("Visit", "notes.Add(note);", "foreach (var c in text) notes.Add(note);"),
    ("Visit", "notes.Add(note);", "again: notes.Add(note); if (notes.Count < 3) goto again;"),
    ("Visit", "var note = Note.Create(text);\n            notes.Add(note);\n            return note;",
     "for (var note = Note.Create(text); notes.Count < 3;) notes.Add(note);\n            return notes[0];"),
    ("Visit", "return new Note { Text = text };", "return text == \"x\" ? Shared : new Note { Text = text };"),
    ("Visit", "return new Note { Text = text };", "if (text == \"x\") return Shared; return new Note { Text = text };"),
    ("Visit", "return new Note { Text = text };", "var made = new Note { Text = text }; Archive.Keep(made); return made;"),
    ("Referral", "void Append(Step step)", "public void Append(Step step)"),
    ("Referral", 'Append(new Step { Target = "origin" })', "Append(Shared)"),
    ("Referral", 'Append(new Step { Target = "origin" })', "new List<Step>().ForEach(Append)"),
    ("Referral", "=> steps.Add(step);", "{ steps.Add(step); Last = step; }"),
    ("Bill", "var bill = new Bill { Id = id };", "var bill = Reuse ?? new Bill { Id = id };"),
    ("Bill", "bill.charges.Add(Charge.Create(amount));", "bill.charges.Add(Charge.Shared);"),
]
# These uses keep the child inside its owner.
KEPT = [
    ("Visit", "notes.Add(note);", "notes.Add(note); note.Trim(); Size = note.Text.Length;"),
    ("Visit", "return new Note { Text = text };", "var made = new Note { Text = text }; made.Trim(); return made;"),
    ("Visit", "var note = Note.Create(text);\n            notes.Add(note);\n            return note;",
     "foreach (var c in text) { var item = Note.Create(text); notes.Add(item); }\n            return notes[0];"),
    ("Referral", "Append(new Step { Target = clinic })", "Forward(new Step { Target = clinic });\n        void Forward(Step next) => Append(next)"),
]
HELPERS = [
    ("public bool Closed", "public Note? Last; public int Size; public bool Closed"),
    ('public string Text { get; private init; } = "";', """public string Text { get; private init; } = "";
        public static readonly Note Shared = new();
        int size;
        public void Trim() => size = Text.Length;
        public void Publish() => Archive.Keep(this);
        public Func<string> Later() => () => Text;"""),
    ("void Append(Step step)", "public Step? Last; static readonly Step Shared = new();\n"
     "        void Append(Step step)"),
    ("public static Bill Create", "static readonly Bill? Reuse;\n        public static Bill Create"),
    ("public decimal Amount", "public static readonly Charge Shared = new(); public decimal Amount"),
    ("public sealed class AccessLog", "public static class Archive { static object? last; "
     "public static void Keep(object item) => last = item; }\n    public sealed class AccessLog"),
]


# The repository name, its first parameter and a state change are all needed for a root candidate.
REPOSITORIES = [
    ("Task AddAsync(Visit", "Task AddAsync(Visit", "Visit", "root-candidate"),
    ("Task AddAsync(Visit", "Task SaveAsync(Visit", "Visit", "root-candidate"),
    ("Task AddAsync(Visit", "Task FindAsync(Visit", "Visit", "uncertain"),
    ("Task AddAsync(Visit visit, CancellationToken token)", "Task AddAsync(CancellationToken token, Visit visit)",
     "Visit", "uncertain"),
    ("interface IVisitRepository", "interface IVisitQueue", "Visit", "uncertain"),
    ("Task AddAsync(Visit visit", "Task AddAsync(AccessLog visit", "AccessLog", "uncertain"),
    ("public sealed class Note\n    {", "public interface INoteRepository { void Add(Note note); }\n"
     "    public sealed class Note\n    {\n        public int Id { get; init; }", "Note", "conflict"),
]


def repositories(source, scan):
    original = source.read_text()
    contexts = scan()["contexts"]
    for old, new, name, status in REPOSITORIES:
        require(original.count(old) == 1, ("ambiguous edit", old))
        source.write_text(original.replace(old, new))
        report = scan()
        found = {a["type"].split(".")[-1]: a["status"] for a in report["aggregates"]}
        require(found[name] == status, (new, found[name]))
        if status == "root-candidate":
            root = next(r for r in report["rootReviews"] if r["type"].endswith("." + name))
            require(root["status"] == "Inferred", "a repository must stay a proposal")
            require([(c["type"], c["candidate"], c["status"]) for c in report["contexts"]] ==
                    [(c["type"], c["candidate"], c["status"]) for c in contexts], "repository changed contexts")
    source.write_text(original)


def ownership(source, scan):
    """Check that ownership depends on every step between creation and insertion."""
    original = source.read_text()

    def change(text, old, new):
        require(text.count(old) == 1, ("ambiguous edit", old))
        return text.replace(old, new)

    base = original
    for old, new in HELPERS:
        base = change(base, old, new)
    for role, edits in (("Child", KEPT), ("Unresolved", BROKEN)):
        for owner, old, new in edits:
            source.write_text(change(base, old, new))
            edges = {e["link"]["owner"].split(".")[-1]: e["role"] for e in scan()["ownership"]}
            require(edges[owner] == role, (role, owner, new))
            require({o for o, r in edges.items() if r != "Child"} - {owner} == {"Plan", "Roster"}, (new, edges))
    source.write_text(original)


def verify(tmp):
    source = tmp / "Clinic/Clinic.cs"
    source.parent.mkdir()
    source.write_text((HERE / "fixtures/Clinic.cs").read_text())
    labels = json.loads((HERE / "fixtures/labels.json").read_bytes())
    project = dict(name="Clinic", layer="Domain", build=True, references=[], files=[str(source)], binaries=[],
                   defines="", imports=IMPORTS, output="Library")
    manifest = tmp / "manifest.json"

    def scan(*options, exit=0, **changes):
        manifest.write_text(json.dumps(dict(root=str(tmp), projects=[{**project, **changes}])))
        result = subprocess.run(["dotnet", DLL, manifest, *options], cwd=tmp, text=True, capture_output=True, timeout=90)
        require(result.returncode == exit, (result.returncode, result.stderr))
        return json.loads(result.stdout) if result.stdout else None

    first = scan()
    counts, model = score(first, labels)
    reviewed = tmp / "model.json"
    reviewed.write_text(json.dumps(model))
    after = scan("--model", str(reviewed))
    counts["writesAfterReview"] = score(after, labels)[0]["writes"]
    require(after["ownership"] == first["ownership"], "a reviewed model changed discovery")

    ownership(source, scan)
    repositories(source, scan)

    # Generated declarations bind but add no evidence. A split type keeps one identity.
    generated = tmp / "Clinic/obj/Extra.g.cs"
    generated.parent.mkdir()
    generated.write_text("namespace Clinic.Care; public sealed class Made : AggregateRoot { public int Id { get; init; } }")
    part = tmp / "Clinic/Part.cs"
    part.write_text("namespace Clinic.Care; public partial class Split { public int Id { get; init; } }\n"
                    "public partial class Split { public Made? Item { get; init; } }")
    wide = scan(files=[str(source), str(generated), str(part)])
    names = [e["type"] for e in wide["entities"]]
    require(names.count("Clinic/Clinic.Care.Split") == 1 and "Clinic/Clinic.Care.Made" not in names, names)
    require(score(wide, labels)[0]["rootMarkers"] == counts["rootMarkers"], "generated code changed the score")
    require(scan(build=False, exit=2), "an incomplete build must keep its report and exit 2")
    require(scan("--layers", "Missing", exit=2) is None, "unknown layer accepted")
    for broken in ({"role": "child"}, {"role": "root", "owner": "x"}, {"role": "guess"}):
        try:
            score(first, {**labels, "types": {**labels["types"], "Clinic/Clinic.Care.Patient": broken}})
        except ValueError:
            continue
        raise ValueError(("accepted label", broken))
    return counts


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        observed = verify(Path(folder).resolve())
    path = HERE / "results/evidence.json"
    evidence = json.loads(path.read_bytes()) if path.exists() else {}
    if "--write" in sys.argv:
        evidence["synthetic"] = observed
        path.write_text(json.dumps(evidence, indent=2) + "\n")
    require(evidence.get("synthetic") == observed, observed)
    print(json.dumps(observed))
