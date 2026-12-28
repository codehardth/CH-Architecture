# POC-03 · C# 15 unions at the Functional Core boundary

[Results](results/outcomes.md) · [Diagnostic evidence](results/evidence.json) · [Architecture policy](architecture.yaml) · [Fixtures](cases.yaml) · [Roslyn analyzer](Analyzer/UnionAnalyzer.cs)

**สรุป** เมื่อเพิ่ม `RequestReview` แล้วลืมแก้ Shell คอมไพเลอร์เตือน `CS8509` ถ้าใส่ `_ =>` ครอบไว้ คำเตือนหายไปและคำสั่งใหม่อาจถูกส่งผิดทาง กฎ DU001 ยังระบุชื่อ case ที่หายไป ส่วน DU002 ชี้ที่ตัวรับทุกกรณี ผลทดสอบตรงตามที่กำหนดทั้ง 47 กรณี รวมการเปลี่ยนกฎทีละข้อ 6 ครั้ง

## Where the controls differ

[Orders.Decide](Demo/Core/Orders.cs) takes an immutable order. It rejects nonpositive amounts, saves amounts up to and including 100,000 cents, and requests review above that limit. The result describes one intended effect.

```csharp
public union OrderEffect(SaveOrder, RejectOrder, RequestReview);
```

[Outbox.Execute](Demo/Shell/Program.cs) dispatches these cases to an in-memory sink. The Shell owns the writes. The following three changes were built with the real MSBuild analyzer references in disposable copies.

| Change | Compiler | CH diagnostics | Build |
|---|---|---|---|
| Remove the review arm | CS8509 promoted to error | DU001 identifies RequestReview | Block |
| Replace it with `_ => "unknown"` | No exhaustiveness warning | DU001 and DU002 | Block |
| Introduce a file type, an array, a callback and an ambient clock read in Core | No compiler finding | DU003, DU004, DU005, FC012 | Block |

The unchanged demo builds cleanly and tests five boundaries. Each order is evaluated twice. The demo checks input snapshots and equal decision values, then delivers each decision twice. Ten attempts produce five stored messages, keyed by order ID. The sink is single-process and assumes a stable ID per order. No live I/O, crash recovery or distributed delivery guarantee is involved.

## Measured results

| Dataset | Pass | Review | Block |
|---|---:|---:|---:|
| 41 cases under the default policy | 10 | 1 | 30 |
| 6 repetitions with a single policy change | 4 | 0 | 2 |

All 47 matched the expected sets of diagnostic IDs and severities. A blocked negative example counts as a successful test. These hand-built cases exercise rules with known answers and do not estimate production accuracy.

Among the 41 baseline fixtures, C# emitted exhaustiveness warnings on two. The union analyzer reported findings in 27 and the Core analyzer reported findings in eight. These groups overlap. The one review-only case invokes a callback that cannot be resolved statically. The fixture host preserves warning severity. The demo treats all warnings as errors, including FC012U, so deployment requires resolving any such warning first.

## What the rules enforce

| ID | Checked scope | Example |
|---|---|---|
| DU000 | Policy or binding failure | Missing entry point, absent policy or effect union in the wrong assembly |
| DU001 | Explicit, unconditional coverage of each named union case in switch statements and expressions | A guarded arm alone leaves some inputs uncovered |
| DU002 | Fallback forms on a union | Discard, var, object, empty property pattern and default label |
| DU003 | Forbidden namespace segments or assembly identities reachable from Core union payloads | A type alias for Shop.Storage.Sql.Row and Vendor.Row from Shop.Storage |
| DU004 | Selected mutable state in Core cases, including nested members | Writable fields, setters, arrays and common mutable collections |
| DU005 | Return type of the configured Core entry point and shape of the configured effect cases | Returning object, embedding a delegate, deferred sequence or interface, or adding an instance method |
| FC012 / FC012U | Core operations, including helper bodies | Block ambient time, I/O and input writes. Request review for unresolved calls |

The YAML sets the assembly, entry point, effect union and denied dependencies. [policy.py](policy.py) validates this small schema and produces JSON for Roslyn. [Demo build targets](Demo/Directory.Build.targets) supply the policy to both projects and load the purity analyzer only for Shop.Core. This POC uses a local policy schema. It does not consume POC-02's layer matrix directly.

Each paired fixture reuses the exact C# and reference selection of its baseline. The runner checks the input hashes and changes exactly one policy field. Allowing discards removes DU002 while DU001 still blocks the missing arm. The relaxed settings exist only in the paired tests. Five malformed policy inputs are also checked separately.

## Reproduce

Use Linux, .NET SDK **11.0.101**, C# 15, Python 3.12 and PyYAML 6.0.3. Roslyn assemblies come from the pinned SDK. No preview language flag or additional NuGet analyzer package is needed.

```bash
cd research/fcis/poc-03
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 run.py --check
```

To refresh the two reports after an intentional change, run `python3 run.py`. To run the demo alone, use `dotnet run --project Demo/Shell -c Release` in the activated environment. Always invoke from this directory for SDK selection.

The [runner](run.py) generates complete sources in `.work/inputs.json`. The [fixture host](Suite/Program.cs) compiles each Core to metadata and gives Shell that reference, then captures compiler and analyzer diagnostics separately. It never executes fixture code. A compiler error, analyzer crash, unexpected diagnostic set, different severity, failed integration check or report drift in check mode fails the run. Disposable build logs stay under `.work/`. The report stores one location and message per emitted diagnostic. Locations are relative to the generated sources.

## Limits and provenance

- Rules inspect direct switches on union-typed inputs. They do not require a switch to exist, track projections through `.Value` or `object`, prove pattern equivalence, or prove that the selected action is correct. A complex exhaustive pattern can still trigger the stricter explicit-case policy.
- Shape checks walk local instance members, type arguments and selected known collections. DU005 deliberately restricts effect payloads to a narrow data model. Unknown external shapes can be rejected conservatively. Constructors, static state, mutable aliases, reflection, default union values and indirect effects require additional review. The traversal reports the first path per rule and case, with a depth limit of 24.
- The configured entry point returns exactly one effect. The analyzer cannot prove that all effects run only in Shell. Verify project membership, analyzer references and suppressions during adoption. This experiment covers Release builds of the demo and synthetic fixtures. Other assemblies and configurations are outside the test.
- [CoreAnalyzer.cs](Purity/CoreAnalyzer.cs) is a source snapshot of [POC-01 at b020ff2](https://github.com/codehardth/CH-Architecture/blob/b020ff2f8689084d63524760fbebd725533455e4/src/CH/CoreAnalyzer.cs), rebuilt against the .NET 11 SDK for independent reproduction while PR #1 is separate. FC012 is a policy block and FC012U records unresolved behavior. A clean run cannot prove purity.
- [POC-02](../poc-02/README.md) covers architecture model and dependency checks. See the [Microsoft C# union reference](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/union) for language behavior.
