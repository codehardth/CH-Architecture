# POC-DISC09 · OPA and the CH policy engine

[Agreement](results/agreement.md) · [Same mistakes](results/faults.md) · [Timing](results/benchmark.md) · [Rego](resolution.rego) · [C# rules](../poc-disc06/Core/Resolver.cs) · [CI](../../../.github/workflows/poc-disc09.yml)

**ควรเปลี่ยน policy engine ของเราไปใช้ OPA ไหม?** จากการทดลองนี้ยังไม่มีเหตุผลพอ OPA เขียนกฎชุดเดียวกันได้และให้ผลตรงกันครบ 4,080 กรณี แต่จับข้อผิดพลาดตอนแก้กฎได้น้อยกว่า และช้ากว่าเมื่อตรวจข้อมูลจำนวนมาก

| เรื่องที่เทียบ | CH (C#) | OPA (Rego) |
|---|---|---|
| ความถูกต้อง | เป็นตัวอ้างอิง | ตรงกันทุกช่องของรายงาน 4,080 จาก 4,080 กรณี |
| จับข้อผิดพลาดก่อนรันเทสต์ | 5 จาก 9 แบบ | 1 จาก 9 แบบ และเพิ่มเป็น 3 เมื่อใช้ schema กับตัดคำสั่งอย่างการอ่านนาฬิกาออก |
| เวลาตรวจ 1,000 routes | ราว 1 ms | ราว 341 ms |
| เปิดโปรแกรมตรวจครั้งเดียว | 278 ms | 33 ms |
| ขนาดกฎ | 115 บรรทัด รวม type | 174 บรรทัด ไม่รวม schema |

ข้อเสนอคือใช้ C# เป็นตัวตัดสินใน `ch-arch` ต่อไป และพิจารณา OPA เฉพาะเมื่อทีมมี OPA อยู่แล้ว หรือต้องการเปลี่ยนกฎโดยไม่ออกเวอร์ชันใหม่ของโปรแกรม

## How it was compared

[DISC06](../poc-disc06/README.md) decides which convention applies to a route or listener, whether the evidence satisfies it, and whether an exception covers the difference. [resolution.rego](resolution.rego) states the same rules in Rego. Both engines receive the same facts, policy and date.

- **Correctness.** Every report must match in full, including each decision, matching rule, exception status and issue. 80 cases replay the 20 recorded DISC06 snapshots under four policy settings. 4,000 are generated from small vocabularies with a fixed seed, so ties, overlaps, duplicate targets and paths that differ by case are common.
- **Explanation.** The reports are identical, so they explain a decision equally well. OPA can also print an evaluation trace without extra code. For one snapshot of nine routes the full trace has 14,201 lines and the failed expressions alone have 1,831. That helps someone debugging a rule. It does not replace the report.
- **Maintenance.** [faults.py](faults.py) makes the same nine mistakes in both engines, then records which build check notices and how the result would change if nobody did.
- **Cost.** [Benchmark.cs](Benchmark.cs) times both engines on the same input.

## What the mistakes showed

- **Rego treats a missing field as undefined, not as an error.** Misspelling `inboxRow` let 8 cases through with a weaker level. Misspelling the level `Block` weakened 111. The C# compiler rejects both.
- **An input schema helps only partly.** `opa check` used it for expressions that start at `input`. It did not follow a fact passed to a function as an argument, so the misspelled fact field still passed.
- **A missing case can remove a decision from the report.** Without its last clause, the Rego policy silently dropped decisions in 95 reports. The C# version of this mistake compiled too, and returned a wrong reason instead.
- **Both can forbid the clock.** CH.Purity rejects it in C#. In OPA, the same protection needs a capabilities file that leaves out built-ins such as `time.now_ns`.
- **Neither notices a wrong rule.** Swapped arguments, a misspelled finding code and an expiry off by one day passed every build check. Only the cases caught them.

If a team does choose OPA, the minimum is `opa check --strict` with a schema and a capabilities file, a test that the number of decisions equals the number of facts, and a rule that an undefined report fails the build.

## Run it

Use the [pinned SDK](global.json), Python 3.12 and OPA 1.23.3 from `research/discovery/poc-disc09`. Set `OPA` if the executable is not on `PATH`.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 faults.py
dotnet run -c Release --no-build -- --bench
```

`--check` compares both engines on all cases. `faults.py` works on temporary copies. Both accept `--write` to refresh the results after reviewing a change.

## Limits

- One policy domain was ported, by the same author who read the C# first. Agreement shows that Rego can express these rules, not that an independent team would write them this way.
- The Rego is a direct port. Indexing, partial evaluation or a WebAssembly build could make it faster and were not tried.
- The nine mistakes were chosen by hand. The counts compare these examples and are not a detection rate.
- The generated cases use invented names and lean towards conflicts, so their mix of results says nothing about real applications.
- Bundle distribution, decision logs, policy signing and the Rego editor tools are reasons teams choose OPA. They were not evaluated.
