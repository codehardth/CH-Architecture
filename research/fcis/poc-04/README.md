# POC-04 · One architecture policy for a .NET 11 solution

[Specification](architecture.yaml) · [32 scenarios](results/outcomes.md) · [Diagnostic evidence](results/evidence.json) · [Example SARIF](results/unexpected-use.sarif)

**สรุป** ใช้ YAML ไฟล์เดียวตรวจทั้งโครงสร้างโปรเจกต์ การเรียกข้ามชั้น ความบริสุทธิ์ของ Core และการจัดการ Union โดยแยกสิ่งที่อนุญาตให้ใช้ ออกจากสิ่งที่ตั้งใจให้ระบบใช้จริง กรณีที่ build ผ่านแต่ตัวตรวจหายไปหรืออ่านกฎผิดชุด จะได้ `check-failed` เสมอในชุดทดสอบนี้

## What changed

[POC-02](../poc-02/README.md) showed that a forbidden reference could remain unused and a model could disagree with code. [POC-03](../poc-03/README.md) checked Core operations and C# 15 unions using a separate schema. This experiment uses one input, one build coordinator and one decision for both sets of concerns.

The [Core](Demo/Core/Orders.cs) returns an `OrderEffect` value. The [Shell](Demo/Shell/Program.cs) routes each effect to the [in-memory Infrastructure outbox](Demo/Infrastructure/Outbox.cs). Neither the sample nor the harness contacts a live service. The clean run delivers five orders twice, checks input snapshots and repeatability, and observes five writes from ten attempts.

### Permissions and design intent

A dependency can be permitted but absent from the design. The Infrastructure layer may reference Core, but the current design expects it to operate on primitive values. The specification records these facts separately.

```yaml
# Excerpt from architecture.yaml
layers:
  Infrastructure:
    project: Infrastructure/Infrastructure.csproj
    assembly: Shop.Infrastructure
    namespace: Shop.Infrastructure
    dependencies: [Core]
expectedUses:
  Core: []
  Infrastructure: []
  Shell: [Core, Infrastructure]
```

The gate compares the allowed edges with the evaluated Release project references and the assembly uses observed by Roslyn. It also compares expected and observed uses in both directions. The expected list must be a subset of the permissions. A forbidden use is reported once as AR001 at the use level. AR005 covers allowed but unexpected uses and missing expected uses.

| Probe | Build | Gate finding |
|---|---|---|
| Core references Infrastructure with no C# use | Succeeds | AR004 blocks the unused project reference |
| Core then uses an Infrastructure type | Fails | AR004 and AR001 identify the reference and the use |
| Shell reaches Core through a transitive reference while its own direct references are legal | Fails | AR001 identifies the forbidden use |
| Shell still calls Infrastructure after the design omits that allowed edge | Fails | AR005 points to the use site |
| Infrastructure has a permitted reference to Core but omits a required use | Fails | AR005 identifies the missing use |
| Disable analyzers, remove either the layer or purity analyzer, or substitute a different policy file | Succeeds in each probe | AR006 prevents a clean verdict |

## Running the gate

Use a trusted checkout containing both `research/fcis/poc-03` and `research/fcis/poc-04`. The tested environment is Linux, SDK 11.0.101, Python 3.12 and PyYAML 6.0.3. The analyzers reference Roslyn from the SDK. MSBuild evaluates project files, imports and custom targets, so run this tool only on trusted projects.

```bash
cd research/fcis/poc-04
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 gate.py
python3 gate.py --root Demo --policy architecture.yaml --json
```

Use **the exit status of gate.py** for CI. A plain application build bypasses the coordinator. The default output shows individual findings and the path to a fresh report. Use `--out DIR` to choose the parent of the run directory. JSON mode writes the decision, references, observed uses, coverage and diagnostic locations to stdout. Each completed scan writes `report.json` and `report.sarif` in its own artifacts directory. SARIF locations are relative to the scanned project root. Compiler logs and per-assembly SARIF files are available there when compilation ran.

| Exit | Status | Interpretation |
|---:|---|---|
| 0 | pass | All required checks completed without findings |
| 1 | block | Policy violation, or a warning promoted by the gate |
| 2 | check-failed | Invalid policy, incomplete evidence, compilation or tool failure |
| 3 | review | Warning requiring human review, such as an opaque callback |

Only 0 is a clean result. The analyzer reports FC012U when it cannot resolve a call. Changing `enforcement.unresolved` from `review` to `block` changes how the coordinator treats warning-only results. It preserves the original warning severity in the evidence.

## How it works

```mermaid
flowchart TD
    A["architecture.yaml"] --> B["Validate policy"]
    B --> C["Evaluate Release references"]
    B --> D["Generate Roslyn inputs"]
    C --> E["Check inventory and cycles"]
    E --> F["Build eligible projects"]
    D --> F
    F --> G["Inspect compiler SARIF"]
    E --> H["Merge findings"]
    G --> H
    H --> I["Decision, JSON and SARIF"]
```

- [spec.py](spec.py) validates a closed YAML schema, including duplicate keys, and reuses the [POC-03 parser](../poc-03/policy.py) for the Core effect contract. [Layer](results/layers.json) and [union](results/architecture.json) inputs are derived files. Edit only the YAML.
- [gate.py](gate.py) discovers projects independently of the policy and asks MSBuild for the evaluated Release configuration. Unmapped projects, incompatible settings and cycles stop the scan before build. A forbidden reference in an otherwise buildable graph is recorded, then the compiler checks whether the code also uses the dependency.
- [Gate.targets](Engine/Gate.targets) is supplied to MSBuild for the scan. It loads the [layer analyzer](Engine/LayerAnalyzer.cs) and [union analyzer](../poc-03/Analyzer/UnionAnalyzer.cs) for all layers. Only Core gets the [purity analyzer](../poc-03/Purity/CoreAnalyzer.cs).
- The compiler emits a CH0001 diagnostic with the layer name, observed mapped uses and a digest of both policy inputs read by that compilation. The coordinator checks the digest independently, verifies rule IDs and analyzer timing metadata, and checks for missing or suppressed diagnostics. A project skipped after a failed dependency is recorded as skipped. An unexplained missing report is a check failure. The verifier never reuses an old scan directory.

| Rule | What is checked |
|---|---|
| AR001 | Disallowed use of a mapped assembly according to Roslyn `GetUsedAssemblyReferences` |
| AR002 | Cycle in evaluated project references, including unused ones |
| AR003 | Missing or extra project, reference outside the inventory, wrong assembly name or top-level namespace |
| AR004 | Forbidden direct ProjectReference even when the target is unused |
| AR005 | Declared versus observed assembly uses |
| AR006 | Missing or mismatched policy and incomplete enforcement evidence |
| IM001 | Writable instance fields, setters, ref returns, arrays and selected mutable collections in Core |
| DU000–DU005 | Effect entry binding, union coverage, fallbacks, infrastructure types, mutable cases and behavior in payloads |
| FC012 / FC012U | Forbidden Core operations and unresolved operations |

### Reproduce the comparison

```bash
python3 -m unittest -v
python3 run.py --jobs 4 --check
```

The first command runs six fast validation tests. The second stages isolated copies of the three sample projects, applies [mutations](cases.yaml), then checks the exact decision and diagnostic ID set for each scenario. It compares SARIF with JSON, checks identical application inputs for policy-only pairs and compares five generated files against the committed results. Only the clean demo executes. Use `--jobs 1` through `--jobs 4` to set concurrency. Omit `--check` to refresh the reports after an intentional change.

**32/32 expected outcomes matched** across 4 passes, 18 blocks, 1 review and 9 deliberate check failures. Six pairs changed only the policy. These cases test specific behaviors and give no estimate of production detection rates.

## Limits

- This pilot maps one SDK project and assembly to each of three roles, targets `net11.0` in Release and requires qualified names. It excludes bin, obj, .git and .work directories. Generated assembly uses and the evaluated project graph are configuration-specific.
- AR005 compares declared uses with compiler evidence for the three mapped assemblies. It cannot observe runtime reflection, service resolution or runtime-only dependencies. It does not import a CALM model or run the four POC-02 tools.
- The digest and telemetry guard against accidental omissions. They are not an attestation against hostile builds or every possible suppression. A trusted build environment is required.
- IM001 and DU004 cover selected state shapes. FC012 is conservative. Neither the gate nor a passing demo proves deep immutability, functional purity, exhaustive runtime dispatch or exactly-once delivery. Native editor integration and packaging remain outside this experiment.
