# POC-05 · Interprocedural purity analysis

[Results](results/outcomes.md) · [SARIF example](results/floating.sarif) · [Policy](architecture.yaml) · [Expected decisions](cases.yaml)

**สรุป** เมื่อเห็นเฉพาะ Core ตัวตรวจยังตัดสินไม่ได้ว่า `Fixed` กับ `Floating` ต่างกันอย่างไร พอเปิดซอร์สของ Pricing และ Rules ให้ตรวจด้วย จะพบว่า `Fixed` คำนวณจากข้อมูลที่รับมา ส่วน `Floating` อ่านเวลาผ่านอีกสองเมธอด ตัวตรวจจึงระบุได้ว่าต้องย้ายการอ่านเวลาไปที่ Shell ตรงไหน ถ้ายังตามโค้ดไปไม่ถึง จะรายงานให้คนตรวจต่อ

## Follow one decision

[Orders.Floating](Demo/Core/Orders.cs#L18) calls [Price.Floating](Demo/Pricing/Price.cs#L8), which calls [Tax.Rate](Demo/Rules/Tax.cs#L6). The final method reads `DateTime.UtcNow.Day`. Two calls with identical inputs can give different results on different days. A possible repair is to read the date once in Shell and pass the applicable rate to Core.

The same build was scanned three times. Only the set of assemblies with visible bodies changed.

| Entry point | Core only | Core, Pricing and Rules | All four including Vendor |
|---|---|---|---|
| Fixed | review | pass | pass |
| Floating | review | block | block |
| VendorQuote | review | review | pass |
| VendorClock | review | review | block |

In the default run, all **33** decisions matched the fixture expectations. Looking only at diagnostics attached to the entry methods gave 1 block, 22 reviews and 10 passes. Following calls and adding uncertainty checks gave **18 blocks, 7 reviews and 8 passes**. The direct column measures attribution. The original analyzer already reports forbidden operations inside helpers when it scans those files.

## Reproduce

Use the full repository on Linux with Python 3.12 and .NET SDK 11.0.101. Only build trusted inputs. MSBuild can execute project targets. The scanner does not invoke the sample methods.

```bash
cd research/fcis/poc-05
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 run.py --check
python3 scan.py --policy poc04.yaml --json
python3 scan.py
```

The suite returns 0 when it reproduces the committed evidence. Run `python3 run.py` to regenerate it. The POC-04 smoke test checks the C# 15 union returned by [Orders.Decide](../poc-04/Demo/Core/Orders.cs) and exits 0. The last command scans the deliberately unsafe demo and **exits 1**. POC-04's gate and policy stay unchanged.

| CLI exit | Meaning |
|---|---|
| 0 · pass | No findings on the paths checked for the configured entries |
| 1 · block | A reachable operation violates FC012, even if other paths are unresolved |
| 2 · check-failed | Invalid policy, missing entry, project mismatch, failed build or analysis error |
| 3 · review | FC012U remains and there is no known violation |

Each scan creates a fresh directory under `.work/` with a JSON report. Completed analyses also write `report.sarif` with a code flow for every finding. Resolve its paths relative to the policy's `root`, e.g. [Demo](Demo/) for [floating.sarif](results/floating.sarif).

## How the scanner works

1. [scan.py](scan.py) reads the project, assembly inventory, entry points and traversal limits from [architecture.yaml](architecture.yaml). [Capture.targets](Engine/Capture.targets) records compiler arguments and project references during a Release rebuild. Each captured project must be declared once under `sources` or `opaque`.
2. [Program.cs](Engine/Program.cs) reconstructs each selected compilation using SDK Roslyn and runs the [POC-03 analyzer](../poc-03/Purity/CoreAnalyzer.cs). [CallIndex.cs](Engine/CallIndex.cs) maps diagnostics to the innermost indexed body. Method keys use the assembly name plus the original documentation ID to distinguish overloads. Local functions add a source offset.
3. A statically bound call into visible source replaces the matching external-source warning with an edge. The original diagnostic stays in [graph.json](results/graph.json). A missing target body becomes a review. The index also models constructors, initializers, property accessors, operators and conversions.
4. Breadth-first traversal visits each reachable node once per entry. [traces.json](results/traces.json) keeps one shortest path per terminal with source coordinates. Reaching a traversal limit before an unseen node creates a review. Tests cover recursion, shared callees, unused helpers, mixed severity, missing entries and incomplete inventory.

## Replay of POC-01

[replay.py](replay.py) recompiles the [original cases](../poc-01/cases.json) and [support code](../poc-01/Lib.cs) on .NET 11 with an inert marker for `EnforcedPureAttribute`. Only the CH analyzer runs here. The archived [three-way comparison](../poc-01/results/matrix.csv) remains the source for the .NET 10 benchmark.

The file-level .NET 11 decisions matched all 72 marked CH results after mapping silence to pass. The graph comparison uses 70 method entries plus a declaration probe for `State` and an initializer probe for `StaticInitializer`. The [CSV](results/replay.csv) also lists four unmarked controls separately.

| Case | File only | Graph with Support opaque | Graph with Support visible | Reason |
|---|---|---|---|---|
| External | review | review | block | `Proxy.Read` reads `Environment.TickCount` |
| ExternalPure | review | review | pass | `Proxy.Twice` only multiplies its argument |
| Lazy | pass | review | review | A separate conservative rule flags enumeration of an injected sequence |

Of 33 known effects, 29 were blocked and 4 still require review (`SharedList`, `MutateList`, `Culture`, `IndirectList`). Of 27 pure cases, 17 passed, 7 need review and **3 were falsely blocked** (`LocalArray`, `Memory`, `LocalSeed`). Source visibility helps resolve external calls. The strict treatment of local writes, in-memory I/O and seeded randomness remains a limitation.

## Limits

- A pass applies only to the selected entries and modeled operations. Retain assembly-wide architecture and declaration checks. Uncalled code can still violate policy.
- The graph is branch-insensitive. Interface calls, open virtual dispatch, delegates and dynamic operations can need review. Lambda bodies, implicit runtime calls and type initialization can be over- or under-reported. The scanner does not establish alias ownership or whether a mutation escapes.
- The pilot supports single-target `net11.0` projects with distinct assembly names. It does not inspect third-party IL, replay source generators, or model all compiler and build customizations. The results help reviewers trace calls. They cannot prove purity.
