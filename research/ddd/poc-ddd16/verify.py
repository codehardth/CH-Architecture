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
