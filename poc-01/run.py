"""Execute from this directory. Python >=3.10; .NET SDK 10.0.100."""

from pathlib import Path
import os, json, sys, subprocess, time, random

os.chdir(Path(__file__).resolve().parent)
os.environ.update(
    DOTNET_CLI_TELEMETRY_OPTOUT="1",
    DOTNET_CLI_UI_LANGUAGE="en-US",
    DOTNET_PROCESSOR_COUNT="4",
)
sdk = "10.0.100"
assert subprocess.check_output(["dotnet", "--version"], text=True).strip() == sdk
base = Path(
    next(
        x.split("[", 1)[1].split("]")[0]
        for x in subprocess.check_output(
            ["dotnet", "--list-sdks"], text=True
        ).splitlines()
        if x.startswith(sdk + " ")
    )
)
csc = base / sdk / "Roslyn/bincore/csc.dll"
refs = sorted(
    (base.parent / "packs/Microsoft.NETCore.App.Ref/10.0.0/ref/net10.0").glob("*.dll")
)
assert len(refs) > 100
w = Path(".work")
w.mkdir(exist_ok=True)
out = Path("results")
out.mkdir(exist_ok=True)
tools = {"Y": "PurityAnalyzer", "R": "Purity.Analyzer", "CH": "CH.Architecture"}
data = json.loads(Path("cases.json").read_text())
if "--built" not in sys.argv:
    for t in tools:
        subprocess.run(
            [
                "dotnet",
                "build",
                "src/" + t,
                "-c",
                "Release",
                "-v:q",
                "-m:1",
                "-p:UseSharedCompilation=false",
            ],
            check=True,
        )


def compile_files(t, files, label):
    cmd = [
        "dotnet",
        str(csc),
        "/nologo",
        "/nostdlib+",
        "/t:library",
        "/optimize+",
        "/deterministic+",
        "/parallel-",
        "/out:.work/" + ("Support" if label == "Lib" else "Cases") + ".dll",
    ] + ["/r:" + str(x) for x in refs]
    if label != "Lib":
        cmd += ["/r:.work/Support.dll"]
    if t != "base":
        cmd += ["/analyzer:src/" + t + "/bin/Release/net10.0/" + tools[t] + ".dll"]
    if label != "time":
        cmd += ["/errorlog:.work/" + label + ".sarif,version=2.1"]
    start = time.perf_counter()
    proc = subprocess.run(cmd + files, capture_output=True, text=True, timeout=150)
    ms = (time.perf_counter() - start) * 1000
    log = proc.stdout + proc.stderr
    if (
        proc.returncode not in (0, 1)
        or "AD0001" in log
        or "AD0002" in log
        or (proc.returncode and ": error " not in log)
    ):
        raise RuntimeError(log[:1800])
    if label == "time" or t == "base":
        if proc.returncode or "warning AD" in log or "warning CS" in log:
            raise RuntimeError(log[:1800])
    else:
        (w / (label + ".log")).write_text(log)
    return ms


compile_files("base", ["Lib.cs", "src/R/EnforcedPureAttribute.cs.txt"], "Lib")
files = {}
for k, x in data.items():
    if not k.isascii() or not k.isidentifier():
        raise ValueError("Unsafe fixture name")
    f = w / (k + (".g" if k == "Generated" else "") + ".cs")
    f.write_text(x["source"])
    files[k] = str(f)


def check(t):
    compile_files(t, list(files.values()), t)
    r = json.loads((w / (t + ".sarif")).read_text(encoding="utf-8-sig"))["runs"][0]
    import urllib.parse

    findings = {k: [] for k in data}
    for d in r["results"]:
        rid = d["ruleId"]
        if rid.startswith(("CS", "AD")):
            raise RuntimeError(d["message"]["text"][:1300])
        loc = d["locations"][0]["physicalLocation"]
        key = Path(urllib.parse.unquote(loc["artifactLocation"]["uri"])).name.split(
            "."
        )[0]
        findings[key].append(
            dict(
                id=rid,
                severity=d["level"],
                message=d["message"]["text"],
                line=loc["region"]["startLine"],
                column=loc["region"]["startColumn"],
            )
        )
    assert findings["Alias"] and not findings["Add"], t
    print(t, len([d for d in findings.values() if d]), flush=True)
    return findings


compile_files("base", list(files.values()), "base")
(out / "timing.json").unlink(missing_ok=True)
raw = {t: check(t) for t in tools}
(out / "diagnostics.json").write_text(json.dumps(raw, indent=2))
if "--fast" in sys.argv:
    (out / "timing.json").unlink(missing_ok=True)
    sys.exit(0)
# Equal successful output path for all tools, including the baseline.
selected = [
    "Add",
    "Local",
    "StringLen",
    "ReadArray",
    "Recursion",
    "Tuple",
    "Const",
    "PropertyPure",
]
assert all(not raw[t][k] for t in tools for k in selected)
paths = []
for k in selected:
    for i in range(16):
        p = w / f"Perf{k}{i}.cs"
        p.write_text(
            data[k]["source"].replace(
                "namespace Probe" + k + ";", f"namespace Perf{k}{i};"
            )
        )
        paths.append(str(p))
rows = []
order = ["base", *tools]
rng = random.Random(42)
for round_id in range(9):
    if round_id in (1, 5):
        rng.shuffle(order)
    order = order[1:] + order[:1]
    row = {"round": round_id}
    for t in order:
        row[t] = round(compile_files(t, paths, "time"), 2)
    rows.append(row)
    print(row, flush=True)
    (out / "timing.json").write_text(json.dumps(rows, indent=2))
