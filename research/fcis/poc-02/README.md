# POC-02 · Declarative architecture for a C# functional core

[Results by case](results/outcomes.md) · [Diagnostics and input hashes](results/evidence.json) · [Layer policy](architecture.yaml) · [Cases and expected outcomes](cases.yaml) · [Generated policies](results/policies/)

**สรุป** ใช้ YAML ชุดเดียวกำหนดทิศทาง dependency ให้เครื่องมือทั้งสี่ได้ เมื่อเอา `Storage` ออกจากรายการที่ `Shell` เรียกได้ ทั้งสี่เปลี่ยนจากผ่านเป็นปฏิเสธโดยไม่แก้โค้ดหรือโมเดล แต่เมื่อโมเดลกับโค้ดขัดกัน CALM ตัดสินตามโมเดล ส่วนอีกสามตัวตัดสินตามโค้ด กฎระดับ layer ยังปล่อยให้ Core อ่านเวลาปัจจุบันและแก้ค่าในอาร์เรย์ที่รับมาได้ จึงควรตรวจ FC012 แยกด้วย

## Can one policy change all four decisions?

**Yes, in this three-layer example.** The `allow-SD` and `flip` fixtures both call `Shop.Storage.Port.Get()` from `Shop.Shell` and declare that connection. Their C#, project files and CALM model have the same combined SHA-256. Removing just one permission in the [second policy](results/flip.yaml) changes every primary decision from pass to reject. The runner checks the input hashes match.

```yaml
version: 1
name: Shop
layers:
  Core: []
  Storage: [Core]
  Shell: [Core, Storage]  # flip changes this to [Core]
```

Each list names permitted direct calls to other layers. The example maps each layer to one project, assembly, namespace and logical CALM node. The generator translates this local schema into four inputs. Each engine evaluates its own rules. Expected outcomes live separately in the case file and do not drive rule generation. The example uses fixed Shop layer names and a single declared connection per model.

## What the tools actually saw

| Experiment | CALM | Guardian analyzer | ArchLinterNet | ArchUnitNET |
|---|---|---|---|---|
| 3 allowed directions | 3 pass | 3 pass | 3 pass | 3 pass |
| 3 forbidden directions | 3 reject | 3 reject | 3 reject | 3 reject |
| Alias, method signature, generic type, `typeof` | 4 reject on model | 4 reject | 4 reject | 4 reject |
| Only the model says Core → Storage | Reject | Pass | Pass | Pass |
| Only the code calls Core → Storage | Pass | Reject | Reject | Reject |
| Core references Storage in the project file, no use in C# | Reject on model | Pass | Pass | Pass |
| New, unmapped Shop.Orphan | Reject on node count | AG000, build blocked | Reject on coverage | Pass |
| Core reads UTC time or mutates its array argument | 2 pass | 2 pass | 2 pass | 2 pass |
| Remove permission for Shell → Storage | Reject | Reject | Reject | Reject |

**17 cases × 4 tools = 68 observations.** Of those, 56 have a predefined expectation and all 56 matched. The 12 code-side observations for unmapped scope, unused reference, clock and mutation are exploratory. CALM has an explicit model expectation for all 17 cases. It sees the declared edge in the four syntax variants and has no C# syntax input. A pass means the configured checks produced no blocking finding. This small suite measures agreement with its own expectations and cannot establish a general detection rate.

### Why the two drift cases matter

In `code-only` the model says Shell → Core. The code instead contains the following call in Core.

```csharp
public static int Call() => Shop.Storage.Port.Get();
```

CALM accepts the declared connection. Guardian reports AG002 at the use site. ArchLinterNet reports the forbidden assembly reference and ArchUnitNET identifies the two types. Reversing the discrepancy in `model-only` reverses all four decisions. **None of these checks directly compares the two graphs.** Two different allowed edges could both pass. A drift check would need to map observed dependencies to the same logical nodes and compare them with the declarations.

### What a layer policy leaves open

- **Assembly contracts matter in this setup.** We reran all 17 cases with only `strict_assembly_dependency` removed from ArchLinterNet. Among the nine code cases expected to reject, namespace rules plus coverage caught only `signature` and `generic` (2/9). Adding the assembly rule caught all nine. The NS column records this extra run outside the score. Multiple layers in a shared assembly would require a separate experiment.
- **Inventory and usage differ.** For `unused-ref` the model includes the forbidden edge and the project declares a reference, but the code never uses the target. Add a project graph check if this alone should block a change. In `unmapped` the runner gives both DLL consumers the extra assembly. ArchLinterNet reports one uncovered namespace. Our ArchUnitNET rules only cover known namespaces. Guardian blocks project mapping, which is reported separately from AG002.
- **Purity is a separate property.** `DateTime.UtcNow` introduces a time dependency. `x[0]++` changes caller-owned state. Both pass the layer checks. None of these four configurations enables a dedicated effect rule. Keep the [FC012 purity experiment](https://github.com/codehardth/CH-Architecture/pull/1) separate.

## Adapters and evidence

| Tool and tested version | Input and decision |
|---|---|
| [FINOS CALM CLI](https://github.com/finos/architecture-as-code) 1.77.2 | [CALM 1.2 pattern](results/policies/pattern.json) fixes the ordered node inventory and enumerates allowed `connects` relationships. The CLI validates a separately generated model. Errors block. Isolated node warnings remain visible. |
| [Architecture Guardian](https://github.com/kbourzayq/arch-guard/blob/main/docs/compiler-analyzer.md) 0.6.0 | The official `ArchitectureGuardian.Analyzers` package reads [project mappings and layer rules](results/policies/architecture.guardian.yaml) during compilation. AG002 is a warning so DLLs can still be emitted. The runner counts it as a rejection even when `dotnet build` exits 0. |
| [ArchLinterNet.Cli](https://github.com/eugenemalaschuk-source/arch-linter-net) 0.10.1 | [Policy v2](results/policies/linter.yml) in strict mode over the freshly built DLLs, with namespace, assembly and namespace coverage contracts. The orphan fixture adds the discovered DLL to the inventory without mapping it to a layer. |
| [TngTech.ArchUnitNET](https://archunitnet.readthedocs.io/en/latest/guide/) 0.13.5 | [C# adapter](archunit/Program.cs) reads [generated deny pairs](results/policies/archunit.json) and evaluates `NotDependOnAny` on the same DLLs. The adapter fails if a configured namespace has zero types. JSON is local adapter input. |

The [separate Guardian CLI probe](results/guardian-cli-probe.json) failed to connect to the MSBuild host in this environment. Exit 2 and `notEvaluated` are excluded from the comparison. No conclusion about whole-solution Guardian scans follows from these results. The one-time probe records its command and normalized issues and is outside the normal runner. For `unmapped` only, the runner records AG000 before emitting DLLs from the same source with analyzers disabled so the other tools can run.

## Reproduce

Tested on Linux with Python 3.12.16, PyYAML 6.0.3, Node.js 24.24.0, npm 11.21.3 and .NET SDK 10.0.100. Use an isolated checkout with npm and NuGet access. The SDK is pinned in this directory. The recorded run used a local NuGet package feed. Set `POC_FEED` to an absolute feed path to use one, or leave it unset for configured NuGet sources.

```bash
cd research/fcis/poc-02
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 -m unittest -v
bash bootstrap.sh
python3 run.py --jobs 2
git diff -- results/
```

The offline Python tests check the committed projections, invalid policies, input identities and scored observations. The full run recreates each named directory under `.runs/`, compiles one isolated solution per case, and refreshes the result matrix, normalized evidence, generated policies and switch policy. Use `--jobs 1` through `--jobs 4` to control concurrency. Raw stdout, stderr, generated C# and models remain in `.runs/<case>/`. The script exits nonzero on a tool failure, invalid output, changed switch input or unexpected scored decision.

## Recommendation for CH-Architecture

Keep the directional layer matrix small. For C# feedback during development, start with Guardian AG002. Use ArchLinterNet with assembly contracts and explicit inventory coverage in CI when layers have separate assemblies. Use ArchUnitNET where the team needs custom C# assertions. Validate the declared design with CALM when maintaining a model. Test project-only references, model drift and FC012 as separate concerns before treating this as a complete FCIS gate.
