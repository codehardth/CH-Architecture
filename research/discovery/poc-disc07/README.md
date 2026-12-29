# POC-DISC07 · Cross-source architecture matching

[Results](results/outcomes.md) · [Decision traces](results/evidence.json) · [Controls](verify.py)

**ชื่อ role ตรงกันพอไหม?** ข้อมูล DISC03 มี `order.read` ทั้งใน realm และสอง client แม้เลือก role ของ `ch-orders` ได้ตรงตัว แต่ mapper เขียนลง `orders_access.roles` ขณะที่ API อ่าน `permission` จึงยังต้องตรวจต่อ เมื่อเปลี่ยนเฉพาะปลายทาง claim ในชุดควบคุม การเชื่อมโยงของสอง route จึงผ่าน การลบ role จาก client ที่ถูกต้องทำให้เหลือหนึ่ง route แม้ยังมีชื่อเดียวกันในที่อื่น

## Experiment

[The adapter](Catalog.cs) constructs 24 bounded comparisons, covering 85 requirements and retaining each candidate, unmatched requirement and unused definition. The two sides are **explicit test pairings**. The fixtures come from different experiments and do not describe one production deployment.

- The first three comparisons replay [IAM02](../../iam/poc-iam02/results/evidence.json) through [DISC06](../poc-disc06/http.yaml) with service label shop on 2027-03-31. Each need points into the corresponding run. Each offer points into the [DISC03 realm](../poc-disc03/fixtures/realm.json). The fixture expects a direct client role grant through ch-web to ch-orders in ch-disc03. The two controls change the mapper claim and then remove the target offer. Structural reachability cannot prove a user's grants.
- A role stays under review when an active mapper has a type the DISC03 reader does not model. A hard-coded claim mapper gave `order.write` to a Keycloak account without any role, so the claim no longer depended on the role. Standard attribute mappers are held back for the same reason. The adapter reads the sender's own mappers and default scopes. It does not consider optional scopes that a caller can request.
- A finding from DISC06 without a route, such as a snapshot issue, an unused rule or an expired exception, becomes a need of its own. It cannot disappear behind linked routes.
- For all 17 [DISC05 deployments](../poc-disc05/results/evidence.json), the independent [reference](fixtures/stock.json) expects one durable stock queue behind a fanout orders exchange in shop. The [DISC04 routing model](../poc-disc04/Core/Routing.cs) resolves the observed key. DISC05 checks the contract, listener, concrete handler and receipts. Each unused cancellation route remains visible. Only queues reachable for the tested publication enter the offer set. Pointers address the normalized queue inventory. The topic comparison substitutes the [DISC04 topic fixture](../poc-disc04/fixtures/declared.json). An empty key no longer reaches stock. Removing every listener and receipt while retaining a destination blocks the publication.
- Consumer or permission evidence that already blocks stays blocked. A changed handler can still reach the same queue. Use DISC05 or DISC06 to test whether that change is acceptable. The presence of a role with a different claim path requires review.

The [pure matcher](Core/Match.cs) uses ordinal keys of kind, namespace, owner and name. It accepts many needs for a single definition. Multiple matching definitions require review. Missing definitions block only for a complete catalog. Incomplete coverage and unused definitions remain visible. An exception supplies no role edge. No provider schemas or product CLI settings change.

## Reproduce

Run here with the pinned SDK and Python 3.12. No credentials, services or additional YAML are required.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 verify.py
```

`--check` also applies [single changes](Controls.cs) to the fixtures and asserts the reason for each result. These controls are not part of the 24 comparisons.

Use `--match` with one normalized `input` object from the traces on stdin. The caller is responsible for the reviewed pairing ID, source completeness and upstream findings. Output contains counts and fixed codes only. Exit codes are 0 Pass, 1 Block, 2 CheckFailed and 3 Review. The results table counts individual needs, while the overall level also accounts for unused offers and incomplete coverage. Use `--write` to regenerate synthetic reports.
