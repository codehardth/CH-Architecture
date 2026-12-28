# POC-DISC04 · RabbitMQ topology discovery

[Results](results/outcomes.md) · [Reference definitions](fixtures/declared.json) · [Inventory](results/inventory.json) · [DISC01 graph](results/graph.json) · [Live evidence](results/evidence.json) · [CI](../../../.github/workflows/poc-disc04.yml)

**ถ้า exchange, queue และ binding ยังเหมือนเดิม ข้อความที่ถูก reject จะไปคิวเดิมเสมอไหม?** กรณีที่ 2 เพิ่ม policy ที่มี priority สูงกว่าเพียงรายการเดียว ทั้ง `stock` และ `audit` ยังได้รับ `order.created` เหมือนเดิม แต่เมื่อ `stock` ปฏิเสธข้อความ RabbitMQ ส่งไป `hold` แทน `dead` กราฟ topic binding ใน DISC01 ยังเหมือนเดิมทุกไบต์

กรณีที่ 4 เปลี่ยน policy ให้ส่งไป `hold` เช่นกัน แต่ queue ระบุ routing key เป็น `rejected` ไว้เอง ข้อความจึงยังไป `dead` ตามที่ออกแบบไว้ การตรวจใช้ไฟล์ definitions ที่ RabbitMQ ส่งออกได้โดยตรง ไม่ต้องเขียน YAML ซ้ำอีกชุด

```mermaid
flowchart TD
    P["orders · order.created"] -->|"order.*"| Q["stock"]
    P -->|"order.#"| E["events · fanout"]
    E --> A["audit"]
    Q -->|"Reject without requeue"| X["failure · direct"]
    X -->|"Baseline · rejected"| D["dead"]
    X -.->|"Higher priority policy · hold"| H["hold"]
```

The two outgoing paths from `failure` show different deployments. The broker took one of them per rejection in cases 1 and 2.

## What the experiment measured

[MQ09](../../messaging/poc-mq09/README.md) checked whether broker permissions can expose new paths. DISC04 asks what the broker can route with the deployed configuration, including the path after a rejection. It compares a reference and a candidate within one virtual host. No Wolverine service or application credentials are needed for the offline comparison.

All 18 deployments matched their expected comparisons and probe destinations. Four retained the reference topology within the measured scope. Fourteen changed a binding, resource or effective dead-letter setting. There were 37 initial queue deliveries and 19 dead-letter deliveries. The fanout dead-letter exchange in case 10 produced two copies from a single rejection.

| Cases | What the probes established |
|---|---|
| 2–5 | A higher priority policy changed the destination. A lower priority policy had no effect. Explicit queue arguments took precedence field by field. A queue specifying just the exchange inherited the policy key. |
| 7–9 | Omitting the dead-letter key reused `order.created`. An explicit empty string produced an empty key. An empty exchange name routed by queue name through the default exchange. |
| 12–15 | Overlapping bindings delivered one copy per queue. Removing the exchange hop removed the audit copy. A return binding between exchanges terminated without a second copy. An extra or replaced binding still counted as structural drift. |
| 16–17 | Changing a binding redirected a rejection without changing the queue policy. A queue and an exchange with the same name remained distinct destinations. |
| 18 | A queue argument that names another exchange replaced the policy exchange. The rejected copy went to `audit`. |

## Inspect or compare exports offline

Build with the [pinned SDK](global.json) from `research/discovery/poc-disc04`. The first commands reproduce the stored comparisons and run the [49 interface checks](verify_cli.py). The last two demonstrate the count-only interfaces using the [synthetic declaration](fixtures/declared.json).

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
python3 verify_cli.py
dotnet run -c Release --no-build -- --inspect < fixtures/declared.json
dotnet run -c Release --no-build -- --compare fixtures/declared.json < fixtures/declared.json
```

For an actual comparison, pass the approved single-vhost definitions file after `--compare` and pipe the candidate export to stdin. Both inputs must identify the same `original_vhost_name` and include `rabbitmq_definition_format` set to `single_virtual_host`, plus explicit arrays for exchanges, queues, bindings, policies and parameters. RabbitMQ 4.0.5 and 4.4.2 write all of these fields. A 3.12.1 export lacks the format and vhost names and returns CheckFailed. Missing arrays cannot stand in for empty collections. If an exchange lacks the `internal` flag, offline inspection reports `UnknownInternal` and requires review. A missing queue type requires review when the export also lacks a default type. A confirmed difference in another field still blocks. RabbitMQ stores operator policies, shovels and federation under `parameters`. They require review because they can move messages without a rejection. An operator policy with a message TTL sent an unread message to `dead` on RabbitMQ 4.0.5. Use redacted exports and keep them outside the checkout. The commands read the inputs into memory and emit only counts and fixed diagnostic codes.

| Exit | Meaning |
|---|---|
| 0 | Pass within the supported scope. Inspection alone assesses completeness and references. |
| 1 | Block on a measured difference. Confirmed differences remain visible alongside review issues. |
| 2 | CheckFailed on invalid input, duplicate identities, conflicting fields or different scopes. |
| 3 | Review when evidence is incomplete, a policy is ambiguous or a feature falls outside the model. |

## Repeat the live experiment

Use the [disposable local RabbitMQ service](compose.yaml) with the management plugin. The harness creates and deletes its own virtual hosts and needs a lab administrator account. The offline interfaces perform no broker operations.

```bash
docker compose up -d --wait
export DISC04_AMQP='amqp://disc04:disc04@127.0.0.1:46478/%2F'
export DISC04_MANAGEMENT_PORT=46479
dotnet run -c Release --no-build -- --check
docker compose down -v
```

[BrokerLab](BrokerLab.cs) imports a fresh [mutation](Cases.cs) for each case and reads the single-vhost definitions endpoint before and after the probe. The lab also queries the exchange list for that vhost. It checks type, durability and auto-delete settings, fills missing `internal` values and rejects conflicting evidence. Only after verifying the requested vhost does it replace the generated fixture name with `shop`. The [reader](DefinitionReader.cs) sorts projected records and drops unrelated broker metadata. The normalized export must match the installed mutation and remain stable across the probe.

The test publishes a unique persistent message with mandatory routing and publisher confirms. It scans all declared queues, acknowledges the other copies and rejects the stock copy without requeue. Expected copy counts bound the wait. The test checks IDs, payloads, observed keys and `x-death` source, original routing key, reason and count, then verifies no ready messages or consumers remain.

After the 18 cases, the lab adds an operator policy and two bindings that differ only by arguments. It confirms that the real export requires review for both.

The initial copies must have `Redelivered=false`. On RabbitMQ 4.4.2 the first receipt in the dead-letter queue can already carry `Redelivered=true` after a rejection. The lab logs that flag separately. It checks for exactly one copy per expected destination, one rejection and no extra deliveries on both broker versions. Missing observations time out and fail the run. [Study](Study.cs) compares the receipts independently with the case expectations and the [routing model](Core/Routing.cs). Use `--write` only to refresh the synthetic evidence after reviewing expectations.

## Scope and interpretation

- [Reconcile](Core/Reconcile.cs) compares typed bindings and resource attributes. For dead-letter settings it compares the effective exchange and key of existing queues. An unused policy or a different source of an identical effective value does not block. Policy names and definitions remain in the inventory.
- Supported routing includes direct, fanout and topic exchanges, exchange-to-exchange bindings, the default exchange for dead letters and one rejection hop. Queue policies cover `.*` and anchored literal names containing ASCII letters, numbers, underscores or hyphens. The model checks explicitly configured dead-letter keys for a reachable destination. When the key is inherited, it only checks that some queue is bound behind the exchange. The lab tests one publication key.
- Unsupported patterns, policy ties, unmodelled arguments, unresolved targets and runtime parameters other than virtual host limits require review. RabbitMQ omits its predeclared `amq.*` exchanges from exports, so a binding or dead-letter route that uses one also requires review. A single-vhost export cannot prove that all cluster settings were included. This study does not establish access rights, delivery guarantees, TTL behavior, retry chains, exclusive or transient runtime resources absent from the export, or complete coverage of all routing keys.
- [Projection](Projection.cs) preserves queues and direct topic-to-queue bindings in DISC01 v1, scoping filters by vhost and exchange. Origins point into the normalized [inventory](results/inventory.json). The companion inventory retains exchange types, typed destinations, policies and queue arguments. The shared schema and product CLI are unchanged.
