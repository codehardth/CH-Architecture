# POC-MQ09 · Event-driven architecture drift

[Comparisons](results/outcomes.md) · [Evidence](results/evidence.json) · [Contract and trials](Fixtures.cs) · [Policy](Core/Drift.cs) · [CI](../../../.github/workflows/poc-mq09.yml)

**ถ้าผู้ส่ง ผู้รับ และ binding ยังเหมือนเดิม เราจะรู้ได้อย่างไรว่าบริการหนึ่งเข้าถึงข้อความเพิ่มขึ้น?** ในกรณีที่ 15 บัญชี Analytics อ่านคิว `stock` ได้ แม้ Wolverine ยังคงส่ง `OrderCreated` ให้ Inventory เพียงบริการเดียว ส่วนกรณีที่ 16 บัญชี Inventory ส่งด้วย key `order.created` ได้ ทั้งที่เจ้าของ event คือ Orders

กรณีที่ 19 มีผลร่วมกันสองอย่าง เมื่อ Inventory ส่งด้วย key นี้ได้และเพิ่ม binding `order.*` ที่คิว `reports` จึงเกิดเส้นทางที่เป็นไปได้จาก Inventory ไปถึง Analytics ผ่าน `order.created` บันทึกผลจะแยกเส้นทางที่สิทธิ์เปิดไว้จากข้อความที่ handler ได้รับจริง

## What changed?

[MQ06](../poc-mq06/README.md) checked traffic and bindings at one point in time. Here two revisions share a fixed contract. Each revision pairs a captured traffic trace with an independently measured RabbitMQ access profile. This design isolates the effect of changing one input while holding another constant.

| Event | Publisher | Key | Queue | Handler service |
|---|---|---|---|---|
| OrderCreated | orders | order.created | stock | inventory |
| StockReserved | inventory | stock.reserved | reports | analytics |

The [Core](Core/Drift.cs) derives the allowed writes and reads from those two declarations. The fixture assumes exclusive ownership of each routing key and queue. There is no second permission list or endpoint YAML to maintain.

```mermaid
flowchart TD
    W["Wolverine sends and handler receipts"] --> G["DISC01 graph"]
    B["RabbitMQ bindings"] --> G
    G --> T["MQ06 topology check"]
    G --> R["Match declared keys to queues"]
    A["Measured publish and read permissions"] --> P["Join permitted paths"]
    R --> P
    C["Event contract"] --> T
    C --> D["Derive required and forbidden operations"]
    A --> D
    T --> M["Compare findings across revisions"]
    D --> M
    P --> E["Possible undeclared paths"]
    C --> E
```

## Results and interpretation

All 34 [expectations](Comparisons.cs) matched. Four comparisons passed, 24 blocked and six required review. RabbitMQ allowed 24 operations and refused 48. The scenarios reuse captures, so these counts describe the chosen controls and cannot estimate a production detection rate.

| What the comparison showed | Cases |
|---|---|
| MQ06 passed the candidate traffic and bindings. Permission probes revealed an extra grant or a required operation that failed. | 15–18, 21, 23, 28 |
| An extra read remained possible when the event was never sent. | 30 |
| Restoring a permission to its intended state removed the finding. Omitting the probe left it unverified. | 22, 27 |
| An undeclared event stopped appearing in the candidate. Its absence did not prove that the code was removed. | 32 |
| Replacing the publisher with Analytics created an observed cycle with Inventory. The wrong owner still blocked. | 4 |
| New routing drift, an existing publisher violation and a repaired grant appeared in one comparison. | 24 |

The candidate blocks on any proven violation, including a persistent one. A previous finding counts as resolved only when the relevant check has evidence in the candidate. MQ06 reports missing traffic only for declared events, so the comparison adds `NotObserved` for an undeclared event that was seen before and is now silent. Conversely, a missing baseline observation can leave the introduction date unknown even when a violation clearly exists now. Missing coverage or a current cycle triggers review in an otherwise clean comparison. Invalid probe sets fail the check. The comparison never accepts a baseline as authorization.

## How the evidence was collected

1. [Create the lab](Lab.cs) with a unique topic exchange and empty queues on a disposable RabbitMQ broker. [AccessLab](AccessLab.cs) creates temporary, unprivileged accounts for three service aliases across six profiles. Each account tries two queue reads and two publish keys. Publish probes use confirms on the unbound exchange. The absence of a route keeps probes out of business queues. A successful empty `basic.get` proves that the read was allowed. Only a broker 403 on the attempted method counts as a refusal. Timeouts and connection failures fail the run. Each account is deleted after use.
2. Capture 14 independent batches with the [MQ06 runner](../poc-mq06/Experiment.cs), including a batch with the listeners exchanged. Wolverine hosts use the lab connection so the test can vary publisher and handler behavior independently of the access measurements. The temporary accounts do not authenticate the traffic traces. The experiment associates both sets by fixture service name.
3. [Project the observations](Projection.cs) through the [DISC01](../../discovery/poc-disc01/README.md) graph. Validate publication stimuli, queue coverage, provider quality and the round trip before invoking the original MQ06 policy. Access probes stay alongside the graph because its v1 schema has no broker permission relation.
4. [Compare revisions](Study.cs) under the same rules. Join allowed writes to matching bindings and allowed reads to show potential paths. Only receipts establish that a handler ran. The read-coverage controls deliberately omit one recorded probe from a revision. The original measurements remain in the evidence.
5. [Assert every case](Comparisons.cs) against independent expectations, including finding identities and permitted paths. [Negative controls](Controls.cs) reject conflicting, repeated and out-of-scope probes and missing or repeated receipts. They also keep a refused operation open until it is measured again. Reordering observations and repeating a route must preserve the same decisions.

## Reproduce

From `research/messaging/poc-mq09` in a full checkout with the [pinned SDK](global.json), replay the recorded inputs without a broker. Replay reconstructs the contract, graphs, deltas and report. A changed file fails verification.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

For a fresh capture use only the [disposable local service](compose.yaml) with the management plugin. The lab needs permission to manage temporary users and grants. It binds to loopback and cleans up run-specific resources.

```bash
docker compose up -d --wait
export MQ09_AMQP='amqp://mq09:mq09@127.0.0.1:45978/%2F'
export MQ09_MANAGEMENT_PORT=45979
dotnet run -c Release --no-build -- --check
docker compose down -v
```

Use `--write` in place of `--check` only to regenerate both result files after reviewing changed expectations. The harness succeeds when every intentional violation and review matches its expectation.

## Scope

The comparison uses one vhost, one topic exchange, two declared keys, two business queues and three service aliases. The inventory covers these combinations only. A broader regex may allow other keys that the test never sends. It does not assess configure rights, alternate exchanges, other principals, Keycloak, credentials used in a deployment or unexecuted source paths. A single observed delivery cannot prove exclusive ownership. A resolved publisher finding means the event was sent again without that publisher. It does not prove that the old code path was removed.

Revisions are controlled combinations of measurements. They do not represent deployment history. Findings use MQ06 code and subject plus a named operation, service and resource for permissions. The fixture uses case-sensitive aliases without slashes. Comparing different contract versions, production discovery and the product CLI remain separate work.
