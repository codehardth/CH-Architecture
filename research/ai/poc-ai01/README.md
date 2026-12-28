# POC-AI01 · Architecture specification integrity

**ทดสอบกรณีที่แก้โค้ดและกฎใน PR เดียวกัน** โค้ด TypeScript เรียก PostgreSQL จาก Core กฎเดิมรายงาน DB001 และ DB002 เมื่อเปลี่ยนให้ Core เรียก driver ได้ ตัวตรวจฐานข้อมูลรายงานว่าง แต่ตัวตรวจความเปลี่ยนแปลงของกฎยังบล็อก แม้ PR จะลบรายการกฎที่ต้องเฝ้าระวังออกจาก YAML ด้วย

[Evidence](results/evidence.json) · [Protected inventory](architecture.yaml) · [Proposed decision](ADR-AI01-001.md)

## Trust boundary

Use an independently supplied full base commit and candidate commit. Run integrity.py and its inventory from the trusted base. The checker reads Git trees and blobs without checking out, importing or executing the candidate. It verifies the local checker and catalog against the base, disables Git replacement objects, treats renames as removal plus addition and uses the base path list for both revisions. Parent selection, authentication and approval remain with the CI host.

| Signal | Action |
|---|---|
| AI101 · Protected path removed | block |
| AI102 · Recognized policy weakening | block |
| AI103 · Protected implementation, evidence or another policy change | review |
| AI104 · New suppression marker | block, existing markers in edited files need review |
| AI105 · Catalog or integrity checker edited | review |
| AI106 · Incomplete comparison, malformed input or unsupported mode | check-failed |

The four policy profiles cover POC-04 Core dependencies, purity, union rules and enforcement, POC-05 entry points and traversal limits, POC-08 forbidden and allowed operations, and POC-DB01 database capabilities. Each event includes the decision ID. An ADR can explain a proposed exception but cannot approve it.

## Reproduce

Use a full repository checkout with Git, Python 3.12 and Node 24. The benchmark uses a temporary Git repository and the existing DB01 TypeScript inspector with the dependencies locked by POC-08.

```sh
npm ci --ignore-scripts --prefix research/fcis/poc-08
cd research/ai/poc-ai01
python3 -m pip install -r requirements.txt
python3 -m unittest -v
python3 benchmark.py
```

36 comparisons matched the expected result, including 21 blocks, 8 reviews, 3 expected failures and 4 passes. Nine additional tests exercise the CLI, trust anchor, stale bases, guarded gate code, file modes, incomplete inputs and checkout isolation. The workflow tests this suite. It does not configure a required repository check.

## Compare two commits

After a trusted base includes this experiment, place its files in a separate trusted checkout. Use a repository containing both commit objects. Take the head SHA from the CI event. Compute the base as the merge base of that head and the protected branch, and place the trusted files from that same revision. Use an isolated Python environment with PyYAML installed.

```sh
BASE_SHA=$(git -C "$OBJECT_REPO" merge-base "$PROTECTED_SHA" "$HEAD_SHA")
python3 -I "$TRUSTED_ROOT/research/ai/poc-ai01/integrity.py" \
  --repo "$OBJECT_REPO" --base "$BASE_SHA" --head "$HEAD_SHA"
```

The base SHA in a pull request event is usually the tip of the target branch. Once that branch moves on, its new files look like removals in the candidate. The checker therefore rejects a base that is not an ancestor of the head. A shallow clone without the common history also fails. An old merge base brings old rules with it, so require an up-to-date branch before relying on the result.

The checker returns JSON and exits 0 for pass, 1 for block, 2 for incomplete evidence and 3 for human review. Incomplete evidence takes priority, followed by block and review. Use a nonzero result to stop automated approval. A base that predates the checker cannot bootstrap trust from the PR. Use the fixture suite to evaluate this first proposal.

## Limits

- Passing this check says only that no covered control change was found. An implementation-only PostgreSQL call deliberately passes the integrity check. Continue running architecture tests against trusted rules.
- The profile recognizes selected changes. Other protected edits require review. Coverage depends on the catalog. The inventory lists every `.mjs` and shell script, Python under poc-* and the C# database inspector. Gate code in another language or location must be added. Unlisted tooling, new suppression mechanisms, generated files and behavior outside tracked files can escape it.
- Suppression detection uses line patterns and can flag comments or string literals. The inventory intentionally routes all changes under src to review because this repository keeps analyzers and tests there.
- The fixture runner uses known local code and data to demonstrate both versions of a rule. Never run that runner from a candidate checkout as the trusted integrity decision.
