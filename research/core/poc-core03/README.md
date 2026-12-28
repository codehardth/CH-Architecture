# POC-CORE03 · Functional policy engine

**ผลทดลอง** โมเดล C# จาก CORE02 และหลักฐานการตรวจเป็นข้อมูลขาเข้าของฟังก์ชันตัดสินใจ ผลตรงกับ CORE01 ทั้ง 16,492 กรณี และตรงกับ POC-04 ทั้ง 32 กรณี เมื่อเปลี่ยนเฉพาะ `enforcement.unresolved` จาก `review` เป็น `block` หลักฐาน FC012U ชุดเดิมเปลี่ยนผลจาก Review เป็น Block

[Recorded outcomes](results/evidence.json) · [Decision union](Core/Decision.cs) · [FCIS rules](Core/Fcis.cs) · [Gate rules](Core/Gate.cs) · [Tests](verify.py)

## Contract

```csharp
public union Decision(Pass, Review, Block, CheckFailed);
```

The .NET 11 Core has two pure entry points. Each consumes immutable values and returns a C# 15 union. The [Shell](Shell/Program.cs) reads YAML and a JSON document, invokes the engine and interprets the result. CH.Purity runs over the engine and the linked CORE02 domain sources together. The Shell links the original version 1 reader and binder. This keeps YAML, JSON, console and filesystem calls outside Core without copying the model or adding purity exemptions.

| Highest priority first | Exit | Meaning |
|---|---:|---|
| CheckFailed | 2 | Invalid input, incomplete checks or analyzer failure |
| Block | 1 | Violation or a warning escalated by the FCIS policy |
| Review | 3 | Unresolved finding requiring review |
| Pass | 0 | No blocking condition or outstanding review |

The first cause at the highest priority is returned. The full input evidence remains with the caller. A missing layer or check slot cannot yield a pass. A missing analyzer can, because the evidence has no field for which analyzers ran. The caller must report that case as AR006.

### FCIS

`Engine.Decide(FcisV1, Evidence)` separates declared project references from actual uses. AR004 checks reference permissions, AR002 detects cycles, AR001 checks forbidden use and AR005 compares uses with design intent. Diagnostic failures such as AR006, DU000, analyzer errors and compiler errors take precedence. A compiler stop after an explicit blocking error can leave layers unobserved in POC-04. That evidence remains blocked. Missing layers without an error yield CheckFailed, including when only warnings are present. An observed empty list is distinct from a missing layer.

### Unified gate

`Engine.Decide(GateV1, ImmutableArray<Check>)` checks the seven mandatory slots in their canonical order and validates every status/exit pair. The gate profile fixes slot membership. Transport addresses, actions and file paths are inputs for analyzers outside this decision. FCIS escalation applies inside the FCIS profile. The unified gate preserves each analyzer's final status.

## Reproduce on a trusted checkout

Use SDK 11.0.101, Python 3.12 and NuGet access for the locked YamlDotNet dependency.

```sh
cd research/core/poc-core03
python3 -m pip install PyYAML==6.0.3
python3 ../poc-core01/selfcheck.py --project-root .
python3 verify.py
```

To run a single decision, pipe a normalized report to the built Shell. This example exits 3 under the checked-in policy.

```sh
dotnet Shell/bin/Release/net11.0/Shell.dll fcis ../../fcis/poc-04/architecture.yaml <<'JSON'
{
  "projectReferences": {"Core":[],"Infrastructure":[],"Shell":["Core","Infrastructure"]},
  "observedUses": {"Core":[],"Infrastructure":[],"Shell":["Core","Infrastructure"]},
  "diagnostics": [{"id":"FC012U","severity":"warning"}]
}
JSON
```

```json
{"status":"review","exit":3,"source":"diagnostics","reason":"FC012U"}
```

For the gate input, each triple contains slot, status and exit code. This example exits 1 because the database violation outranks frontend review.

```sh
dotnet Shell/bin/Release/net11.0/Shell.dll gate ../../fcis/poc-13/architecture.yaml <<'JSON'
[["backend","pass",0],["frontend","review",3],["database","block",1],
 ["rest","pass",0],["grpc","pass",0],["sse","pass",0],["ws","pass",0]]
JSON
```

## What the tests establish

| Check | Observation |
|---|---|
| CORE01 differential replay | All 16,492 tokens match the original answer key byte for byte on two runs. All four process exits verified separately. |
| POC-04 replay | 32 matched decisions from recorded evidence and reconstructed YAML variants. 4 pass, 1 review, 18 block and 9 check-failed. Expected verdicts are withheld from the Shell. |
| Independent graph oracle | [Tests](Tests/Program.cs) compare all 512 directed three-layer graphs to transitive closure, finding 487 cyclic graphs. |
| 25 targeted probes | Includes graph-only decisions, a change to expected uses, diagnostic precedence, missing observations, malformed JSON, undecodable text and wrong profile. |
| Repeatability | Same values after an intervening different decision. Input snapshots unchanged on both paths. |
| Union exhaustiveness | A disposable copy of the real Shell omits CheckFailed. The build must fail specifically with CS8509. |
| Purity | Clean builds bracket a clock read (FC012), unknown callback (FC012U) and the advisory array-length check. |

The test-only `gate <spec> --batch` transport takes a JSON array of cases and returns one status/exit token per case. Its process exit reports transport success. Use the single-case command for enforcement. Run `python3 verify.py --record` only to review an intentional snapshot update.

## Limits

The engine trusts normalized analyzer evidence. It does not run scanners, verify evidence provenance or infer missing compiler diagnostics. Replay exercises the policy over recorded observations. A fabricated clean report could still pass. CORE04 is the proposed place to define plugin contracts, analyzer coverage and failure handling. The current graph is fixed to three roles. The purity check covers the compiled Core, with wider framework self-checks planned for CORE06.
