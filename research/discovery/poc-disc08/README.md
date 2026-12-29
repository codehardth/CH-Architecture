# POC-DISC08 · Architecture snapshots and drift

[Outcomes](results/outcomes.md) · [Changed facts and origins](results/evidence.json) · [Comparator](Core/Evolution.cs)

**การย้ายบรรทัดไม่ได้เปลี่ยนสิทธิ์** การย้าย role ชื่อเดียวกันไปอีก client ทำให้เกิดทั้งการถอนและการเพิ่ม ส่วนการส่งออก binding ไม่ครบยังยืนยันไม่ได้ว่าคิวถูกถอดจริง

The 19 comparisons replay the [54 DISC01 observations](../poc-disc01/results/graph.json) and controlled edits. Every run repeats with reordered evidence. The adapter fixes the expected providers and calls DISC01 validation on both sides. Keys include provider, typed subject, relation and typed target. Names are scoped and case-sensitive. A source line, locator or duplicate origin does not change a key. New or removed **semantic** IDs still matter. Neither this adapter nor the comparator guesses that two renamed resources are equivalent.

The comparison distinguishes observed changes from uncertain absence. Completeness is evaluated on the side where an edge is absent. An inferred claim cannot confirm a removal. An incomplete source forces review even when the rest of the graph is unchanged. Known changes remain in the report. Unsupported schemas, invalid graphs and dataset mismatches fail the check. The same revision ID may be compared with itself only when the facts, coverage and warnings are equal, so a date-based policy can run again without a commit. A revision ID that returns different facts fails the check. Changing a fact does not establish a policy violation. [IAM09](../../iam/poc-iam09/README.md) and [AI04](../../ai/poc-ai04/README.md) add that decision.

Run here with the pinned SDK and Python 3.12.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 verify.py
```

[Controls](Controls.cs) call the comparator directly for cases that the graph adapter would stop first. They also check that an empty export marked complete is reviewed rather than read as a removal.

Use `--compare` with a JSON array of two DISC01 graphs on stdin, trusted baseline first. The command returns counts and a verdict only. Exit codes are 0 Stable, 1 Changed, 2 CheckFailed and 3 Review. The caller supplies comparable captures, their order and truthful coverage. The reports use synthetic examples and are regenerated with `--write`.
