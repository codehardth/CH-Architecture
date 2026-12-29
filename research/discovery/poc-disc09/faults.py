"""Make the same mistake in both engines and record what notices it.

Build Disc09 first. Set OPA to the opa executable. Use --write to refresh results/faults.md.
"""
import json
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor

HERE = pathlib.Path(__file__).resolve().parent
CORE = HERE.parent / "poc-disc06/Core"
BUILD = HERE / "bin/Release/net10.0"
OPA = os.environ.get("OPA", "opa")
# An undefined report becomes null instead of shortening the list.
QUERY = ("[object.get(o, \"report\", null) | some c in input; "
         "o := {k: v | k := \"report\"; v := data.ch.resolution.report with input as c}]")
RANK = {"Pass": 0, "Review": 1, "Block": 2, "CheckFailed": 3}

# Name, C# text and replacement, Rego text and replacement. Each text must occur exactly once.
FAULTS = [
    ("Misspelled fact field", "fact.InboxRow == false", "fact.InboxRows == false",
     "fact.inboxRow == false", "fact.inboxRows == false"),
    ("Misspelled policy field", "policy.Exceptions.SingleOrDefault(", "policy.Exception.SingleOrDefault(",
     "some entry in input.policy.exceptions\n\tentry.target == fact.target",
     "some entry in input.policy.exception\n\tentry.target == fact.target"),
    ("Misspelled level", 'Level.Block, "ProcessingMismatch"', 'Level.Blokc, "ProcessingMismatch"',
     '"Block", "ProcessingMismatch"', '"Blokc", "ProcessingMismatch"'),
    ("Last case left out", 'return prior.Level == Level.Review ? prior : new(Level.Pass, "ProcessingConfirmed");',
     "if (prior.Level == Level.Review) return prior;",
     '} else := finding("Pass", "ProcessingConfirmed")', "}"),
    ("One argument too few", "Expand(r.Require, target)", "Expand(r.Require)",
     "expand(rule.require, target) |", "expand(rule.require) |"),
    ("Policy reads the clock", "today <= approval.Expires", "DateOnly.FromDateTime(DateTime.UtcNow) <= approval.Expires",
     "input.today <= entry.expires", "substring(time.format(time.now_ns()), 0, 10) <= entry.expires"),
    ("Arguments in the wrong order", "policy.Conventions.Where(r => Includes(r.Scope, target))",
     "policy.Conventions.Where(r => Includes(target, r.Scope))",
     "includes(rule.scope, target)}", "includes(target, rule.scope)}"),
    ("Misspelled finding code", 'prior.Code == "NoPolicy"', 'prior.Code == "NoPolicies"',
     '"AllowAnonymous", "NoPolicy"', '"AllowAnonymous", "NoPolicies"'),
    ("Expiry off by one day", "today <= approval.Expires", "today < approval.Expires",
     "input.today <= entry.expires", "input.today < entry.expires"),
]

# The same rules in another common style. The clean text must still agree on every case before its mistake counts.
STYLES = [
    ("Misspelled level, with levels as named constants",
     [('finding("Block", "ProcessingMismatch")', 'finding(block, "ProcessingMismatch")'),
      ("package ch.resolution\n", 'package ch.resolution\n\nblock := "Block"\n')],
     'finding(block, "ProcessingMismatch")', 'finding(blokc, "ProcessingMismatch")'),
    ("Misspelled fact field, with the fact read through `input`",
     [("\tfact.inboxRow == false\n", "\tno_row(fact)\n"),
      ("package ch.resolution\n", "package ch.resolution\n\nno_row(fact) if {\n\tsome seen in input.facts\n"
       "\tseen == fact\n\tseen.inboxRow == false\n}\n")],
     "seen.inboxRow == false", "seen.inboxRows == false"),
]


def change(text, old, new):
    if text.count(old) != 1:
        raise SystemExit(f"Expected exactly one match for {old!r}")
    return text.replace(old, new)


def run(*command, **options):
    return subprocess.run(command, capture_output=True, text=True, timeout=120, **options)


def effect(expected, actual):
    """Describe how far the changed engine moved from the agreed answers."""
    changed = sum(a != b for a, b in zip(expected, actual, strict=True))
    if not changed:
        return "no difference"
    weaker = lost = 0
    for before, after in zip(expected, actual, strict=True):
        if after is None:
            lost += 1
            continue
        # A level that no longer exists has no rank and cannot block anything.
        weaker += RANK.get(after["level"], -1) < RANK[before["level"]]
        lost += len(after["decisions"]) < len(before["decisions"])
    return f"{changed} reports differ, {weaker} with a weaker level, {lost} incomplete"


def csharp(index, old, new, expected):
    # Same folder depth as DISC06, so the analyzer reference resolves.
    work = pathlib.Path(tempfile.mkdtemp(prefix=f".fault{index}-", dir=HERE))
    try:
        for name in ("Model.cs", "Resolver.cs", "Resolution.Core.csproj"):
            shutil.copy(CORE / name, work / name)
        source = work / "Resolver.cs"
        source.write_text(change(source.read_text(), old, new))
        built = run("dotnet", "build", "-c", "Release", "--nologo", cwd=work)
        if built.returncode:
            codes = sorted({part.split(":")[0] for line in built.stdout.splitlines()
                            for part in line.split("error ")[1:]})
            if not codes or not all(code.startswith(("CS", "FC")) for code in codes):
                raise SystemExit(f"The build failed for another reason: {codes}\n{built.stdout[-2000:]}")
            return "caught by " + ("CH.Purity" if codes[0].startswith("FC") else "compiler") + f" ({', '.join(codes)})", "—"
        copy = work / "run"
        shutil.copytree(BUILD, copy)
        shutil.copy(work / "bin/Release/net10.0/Resolution.Core.dll", copy)
        output = work / "out"
        output.mkdir()
        ran = run("dotnet", str(copy / "Disc09.dll"), "--corpus", str(output), cwd=HERE)
        if ran.returncode:
            raise SystemExit(ran.stderr)
        return "not caught", effect(expected, json.loads((output / "answers.json").read_text()))
    finally:
        shutil.rmtree(work)


def rego(old, new, corpus, expected, text=None, requests_file="requests.json"):
    with tempfile.TemporaryDirectory() as folder:
        source = pathlib.Path(folder) / "resolution.rego"
        source.write_text(change(text or (HERE / "resolution.rego").read_text(), old, new))
        plain = run(OPA, "check", str(source)).returncode
        strict = run(OPA, "check", "--strict", "--schema", str(corpus / "input.schema.json"),
                     "--capabilities", str(corpus / "capabilities.json"), str(source)).returncode
        found = ("caught" if plain else "not caught", "caught" if strict else "not caught")
        if plain:
            return *found, "—"
        with open(corpus / requests_file) as requests:
            ran = run(OPA, "eval", "--format", "json", "--stdin-input", "--data", str(source), QUERY, stdin=requests)
        if ran.returncode:
            return *found, "evaluation fails"
        return *found, effect(expected, json.loads(ran.stdout)["result"][0]["expressions"][0]["value"])


def without_nulls(value):
    if isinstance(value, dict):
        return {k: without_nulls(v) for k, v in value.items() if v is not None}
    return [without_nulls(v) for v in value] if isinstance(value, list) else value


def style(item, corpus, expected):
    name, rewrite, old, new = item
    text = (HERE / "resolution.rego").read_text()
    for before, after in rewrite:
        text = change(text, before, after)
    if rego(old, old, corpus, expected, text) != ("not caught", "not caught", "no difference"):
        raise SystemExit(f"The rewritten policy must agree first: {name}")
    return name, rego(old, new, corpus, expected, text)


def main():
    with tempfile.TemporaryDirectory() as folder:
        corpus = pathlib.Path(folder)
        made = run("dotnet", str(BUILD / "Disc09.dll"), "--corpus", folder, cwd=HERE)
        if made.returncode:
            raise SystemExit(made.stderr)
        expected = json.loads((corpus / "answers.json").read_text())
        allowed = json.loads(run(OPA, "capabilities", "--current").stdout)
        # Leave out every built-in whose answer depends on anything but its arguments.
        allowed["builtins"] = [b for b in allowed["builtins"] if not b.get("nondeterministic")]
        (corpus / "capabilities.json").write_text(json.dumps(allowed))
        clean = run(OPA, "check", "--strict", "--schema", str(corpus / "input.schema.json"),
                    "--capabilities", str(corpus / "capabilities.json"), str(HERE / "resolution.rego"))
        if clean.returncode:
            raise SystemExit("The unchanged policy must pass\n" + clean.stderr)

        def study(item):
            index, (name, old, new, before, after) = item
            return name, csharp(index, old, new, expected), rego(before, after, corpus, expected)

        with ThreadPoolExecutor(3) as pool:
            rows = list(pool.map(study, enumerate(FAULTS)))
            styles = list(pool.map(lambda item: style(item, corpus, expected), STYLES))
        requests = json.loads((corpus / "requests.json").read_text())
        (corpus / "short.json").write_text(json.dumps(without_nulls(requests)))
        nulls = rego("package ch.resolution", "package ch.resolution", corpus, expected, requests_file="short.json")[2]
    lines = [
        "# POC-DISC09 · The same mistake in both engines", "",
        "[Experiment](../README.md) · [Agreement](agreement.md) · [Script](../faults.py)", "",
        f"Each row makes one change. The effect column runs the changed engine on the {len(expected)} agreed cases. "
        "The strict column adds an input schema exported from the C# types and removes built-ins such as the clock.", "",
        "| Mistake | C# build | Effect in C# | `opa check` | With `--strict`, schema and capabilities | Effect in OPA |",
        "|---|---|---|---|---|---|",
    ]
    for name, (build, shipped), (plain, strict, result) in rows:
        # The clock changes this answer from day to day.
        if name == "Policy reads the clock":
            result = "depends on the day it runs"
        lines.append(f"| {name} | {build} | {shipped} | {plain} | {strict} | {result} |")
    lines += ["", "## How much depends on the Rego style", "",
              "The policy above is a direct port. Two of its mistakes are caught when the rule is written another way. "
              "Each rewritten policy first gave the agreed answer on every case.", "",
              "| Mistake | `opa check` | With `--strict`, schema and capabilities |", "|---|---|---|"]
    lines += [f"| {name} | {plain} | {strict} |" for name, (plain, strict, _) in styles]
    lines += ["", "## Input without null fields", "",
              "Some JSON writers leave out a field that is null. With the unchanged policy and those fields removed from the input: "
              + nulls + ". OPA gives no error."]
    report = "\n".join(lines) + "\n"
    path = HERE / "results/faults.md"
    if "--write" in sys.argv[1:]:
        path.write_text(report)
    elif path.read_text() != report:
        raise SystemExit("Results changed\n" + report)
    print(report if "--write" in sys.argv[1:] else f"{len(rows)} mistakes gave the recorded results")


if __name__ == "__main__":
    main()
