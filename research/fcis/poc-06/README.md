# POC-06 · Alias and escape analysis

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Fixtures](cases.yaml) · [CSV](results/matrix.csv)

**สรุป** ตัวทดลองติดตามว่าตัวแปรหลายตัวอ้างถึงข้อมูลชิ้นเดียวกันหรือไม่ ถ้า helper แก้รายการที่เพิ่งสร้างและใช้เฉพาะในฟังก์ชัน ผลอาจผ่านได้ แต่ถ้าส่งรายการของผู้เรียกให้ helper เดียวกันแก้ ผลเป็น Block กรณีที่ยังสรุปไม่ได้ เช่น ส่งต่อให้ callback หรือคืนออบเจ็กต์ที่แก้ไขได้ ให้คนตรวจต่อ กฎเดิมยังอยู่ครบและไม่ได้เปลี่ยนผลของ gate บน main

## One write, two receivers

The `BothContexts` fixture uses a single helper twice.

```csharp
public static void F(List<int> x)
{
    Push(new List<int>());
    Push(x);
}
static void Push(List<int> t) => t.Add(1);
```

Both visits reach the same source offset inside `Push`. The first receiver belongs to this invocation. The second aliases the caller's list. The candidate records both events and blocks the entry. Move the caller-visible write to Shell, or return a value describing the change. An alias such as `var t = x` does not copy the collection.

## What was compared

The [runner](run.py) compiles 33 new probes plus 15 selected [POC-01 inputs](../poc-01/cases.json) in memory. Each source has one public static `Case.F` entry. The two attributes used by the historical sources are inert markers. The harness invokes Roslyn only. It never invokes the probe methods.

- **Strict** uses every diagnostic for that source from the unchanged [POC-03 CoreAnalyzer](../poc-03/Purity/CoreAnalyzer.cs). FC012 blocks and FC012U requests review. The runner verifies that all 15 selected strict decisions agree with the source-visible column of the [POC-05 replay](../poc-05/results/replay.csv). One is an unmarked control. This is a targeted subset of the earlier suite.
- **Candidate** uses the same evidence plus [ownership traces](Ownership.cs). It re-evaluates only recognized write and list diagnostics at matching spans. Unrelated diagnostics still apply. The evidence records the original message, whether the operation was modeled, its origin, path and zero-based UTF-16 source offset. The exact inputs are retained under `.work/`.
- A block takes precedence over review. A pass means no remaining finding within this experiment. The strict gate and previous experiments are unchanged.

## Findings

All 48 expected candidate verdicts matched. The strict column recorded 30 blocks, 15 reviews and 3 passes. The candidate recorded 26 blocks, 10 reviews and 12 passes.

| Historical cases | Change | Explanation |
|---|---|---|
| LocalArray, UnmarkedLocalArray | block → pass | Fresh array, scalar return |
| LocalList | review → pass | Local list, Add and Count |
| MutateList, IndirectList | review → block | Caller-owned list mutated directly or through a helper |
| SharedList | review → block | Static readonly reference to a mutable list |
| Memory, LocalSeed | block → block | Both known false positives remain outside the model |
| Culture | review → review | Ambient culture is outside ownership analysis |

The new probes also cover a fresh wrapper containing a borrowed list, aliases that survive reassignment, a cyclic return, conditional receivers, callback escape, and C# receiver evaluation before a rebinding on the right-hand side. A returned mutable object is a review policy choice, not evidence of an external write.

## Reproduce

Use a trusted full checkout on Linux with Python 3.12 and SDK 11.0.101. The project references the POC-03 analyzer directly.

```bash
cd research/fcis/poc-06
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 run.py --check
```

Use `python3 run.py` to regenerate evidence. A compiler error, analyzer failure, unexpected suppression, failed assertion or evidence mismatch fails the run. The suite succeeds when expected violations are observed.

## Scope and limits

The interpreter tracks identities of fresh allocations, inputs and static fields. Each helper invocation gets its own locals and shares the argument objects. Escapes invalidate fresh ownership recursively through recorded fields. Supported shapes include integer arrays, selected operations on concrete `List<int>` (empty constructor, Add, Clear, RemoveAt and Count), simple field-only sealed holders and non-generic static helpers in the same file. The call budget is 128 visits and 8 active frames. Recursion detection is conservative by method name.

This is a fixture interpreter. It does not analyze arbitrary assemblies or replace POC-05's cross-assembly graph. Unsupported control flow, runtime dispatch and opaque calls can leave paths unresolved. Simple conditional choices are modeled, without a general control-flow fixpoint, field alias sets, ref lifetime analysis or a general model for properties, exceptions, generics, threads and framework APIs. Results must not be extrapolated to purity guarantees or production detection rates.
