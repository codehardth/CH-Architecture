# POC-AI04 · Architecture drift across revisions

[Timeline](results/outcomes.md) · [Full inputs, reasons and risk episodes](results/evidence.json) · [Decision](ADR-AI04-001.md)

**ความเสี่ยงที่เคยอนุมัติอาจกลับมาผิดกฎได้โดยไม่มี diff** วันที่ 4 สิทธิ์เขียนหมดอายุแม้ข้อมูลเหมือนวันที่ 3 วันที่ 6 เก็บข้อมูลไม่ได้จึงยังปิดความเสี่ยงไม่ได้ วันที่ 9 สิทธิ์เขียนและ dependency ที่เคยแก้แล้วกลับมาอีกครั้ง ระบบนับเป็นครั้งที่สองและเก็บจุดเริ่มต้นเดิมไว้

## What the run measures

[The driver](history.py) creates a temporary Git repository with 13 deterministic commits, then reads blobs by full revision ID along the first-parent path. These hashes identify commits in the temporary repository. One trusted day is assigned per commit by the experiment. A profile label selects an explicitly paired [IAM09 observation](../../iam/poc-iam09/results/grants.json). The current candidate's ledger is compared with the original bytes but never supplies approval. The Git fixture includes both a proposed extension of its own approval and an edit with no accompanying fact changes.

[DISC08](../../discovery/poc-disc08/README.md) compares structural facts. [IAM09](../../iam/poc-iam09/README.md) checks the current facts against mandatory edges and exact, dated approvals. [History](Core/History.cs) retains the first observation and counts episodes. A proven removal closes an episode. Partial evidence leaves an unresolved finding open. A known unapproved dependency blocks even when other coverage is missing. A complete capture after a gap can close a risk while the comparison itself still requires review.

A change to the approved package version creates a new identity. Reordering references, changing repository metadata and switching between equivalent grant profiles create no semantic diff. The policy still runs for each revision. The same revision can also be evaluated again on a later day with the same parent, facts and ledger. [Controls](Controls.cs) use this to show the approval expiring on day 4 without any commit. Other repeats of a revision ID, broken parent links and a backwards clock are rejected.

A risk is `Introduced` only when the comparison proves that the revision added it. A risk already present in the first capture, or first seen after a gap, is `FirstObserved`. The harness reruns the same input and compares full output.

## Reproduce

Run here with Git, Python 3.12 and the pinned .NET SDK. No network or Keycloak server is needed after restore. The [combined workflow](../../../.github/workflows/architecture-drift.yml) checks fresh IAM09 grants first.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
python3 history.py
```

Use `python3 history.py --write` to regenerate the two reports. The extractor supports only the fixture's direct literal project references and exact three-part package versions. It never builds candidate code. Conditional items, imports, malformed XML and unsupported forms reduce coverage, and `history.py` checks 19 supported and unsupported project forms on every run. This is a reproducible experiment on synthetic history. An observation from outside Git that changes under the same revision ID, such as a new Keycloak export, is rejected and needs its own revision identity. It does not scan a live PR, evaluate MSBuild, inventory transitive dependencies, decide authorship or authorize a change to the trusted ledger.
