# POC-MQ04 · Consumer idempotency and deduplication

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](Policy.cs) · [Consumer](Consumer.cs) · [Scenarios](Scenarios.cs)

**ถ้าคำสั่งจองสินค้า 3 ชิ้นมาถึงสองครั้ง คลังควรจองกี่ชิ้น?** เมื่อใช้ Message ID เดิม Wolverine รับเข้า handler ครั้งเดียว แต่เมื่อผู้ส่งสร้าง ID ใหม่ให้คำสั่งเดิม การใช้ durable inbox อย่างเดียวทำให้จอง 6 ชิ้นได้ การทดสอบนี้จึงตรวจทั้งจำนวนครั้งที่เข้า handler และรายการจองที่ commit ลง PostgreSQL

**จุดที่ต้องระวัง** ในตัวอย่างนี้ handler เปิดและ commit transaction ของ Npgsql เอง หากเกิดข้อผิดพลาดหลัง commit แล้ว Wolverine retry แม้ใช้ `[Deduplicated]` ก็ยังพบรายการจองสองรายการ เมื่อบันทึกคีย์กันซ้ำกับการจองใน transaction เดียวกันเหลือรายการเดียว การทดลองนี้ใช้ Wolverine 7.4.3 และจำกัดข้อสรุปไว้ที่การตั้งค่าด้านล่าง

## Business rule

Reserve once per **(consumer, tenant, operation)**. A new envelope ID does not create a new operation. Different consumers, tenants or operations must remain independent. Reusing a key with changed units must raise a conflict signal and preserve the first reservation. The fixture records conflicts in memory for verification. A production system would also need to decide how to report or quarantine them.

[MQ03](../poc-mq03/README.md) tests process failure at message delivery boundaries. Here the integration harness feeds observations to a [pure policy](Policy.cs). It compares committed rows with the expected requests, including their quantities and multiplicities. A negative control must exhibit its specific predicted violation. An unexpected loss, extra call, missing receipt, unobserved fault or timeout fails the run.

## What the worker does

All cases use RabbitMQ and a PostgreSQL-backed Wolverine durable inbox. Inbox retention and the logical deduplication window are both ten minutes. The runner publishes persistent JSON with confirms and mandatory routing, sets AMQP `MessageId` and the Wolverine `id` header to the same GUID and checks the IDs against the real inbox. It drains the host before reading committed effects.

| Guard | Additional behavior | Observation |
|---|---|---|
| Inbox | Use the Wolverine envelope identity alone. | A replay with the original ID stopped at the inbox. Two new IDs for one request reserved twice. |
| WolverineKey | Apply `[Deduplicated]` to a key computed from the three scope fields. | Serial and overlapping repeats stopped before a second handler call. Changed units under the same key were silently suppressed. |
| CheckThenInsert | Read existing effects before inserting, with no unique constraint. | Two workers read an empty state before either inserted. Both committed. |
| Receipt | Use a unique key and insert the receipt and effect in one local transaction. | Concurrent deliveries and retries committed one effect. A changed quantity was detected. |

```mermaid
flowchart TD
    Begin["Begin transaction"] --> Claim{"Receipt inserted?"}
    Claim -->|Yes| Write["Record reservation"]
    Write --> Commit["Commit both rows"]
    Claim -->|No| Compare{"Same quantity?"}
    Compare -->|Yes| Skip["Skip duplicate"]
    Compare -->|No| Conflict["Report conflict"]
    Write -->|Injected failure| Rollback["Roll back both rows"]
    Rollback --> Retry["Retry handler"]
    Commit -->|Injected failure| Retry
    Retry --> Begin
```

The effects table deliberately permits repeated rows. Only the receipt table enforces uniqueness. Under READ COMMITTED the losing insert uses `ON CONFLICT DO NOTHING`, then a separate query reads the winning quantity.

## How to reproduce

Use the pinned .NET SDK in [global.json](global.json) and disposable PostgreSQL 17 and RabbitMQ 4 services. The commands below run from `poc-mq04`. The [CI workflow](../.github/workflows/poc-mq04.yml) runs the same check against isolated service containers.

```bash
docker compose up -d --wait
export MQ04_PG='Host=127.0.0.1;Port=25432;Username=mq04;Password=mq04;Database=mq04'
export MQ04_AMQP='amqp://mq04:mq04@127.0.0.1:25678/%2F'
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
docker compose down -v
```

The expected final line is `Verified 15 scenarios including 5 detected negative controls.` Wolverine logs four injected exceptions during the retry cases. Use `--write` instead of `--check` only to refresh reviewed evidence. Both modes run the same assertions. The JSON replaces random envelope IDs with scenario-local ordinals and sorts database rows for stable comparisons.

## How to interpret the boundaries

- Cases 9–11 force overlap with signals. Case 9 holds the first transaction open until the second ID is handled. Cases 10–11 require two distinct handler executions to meet before either can write. Queue parallelism is four in one Wolverine host.
- Cases 12–15 throw once before or after the Npgsql commit and let Wolverine retry once. The database transaction in this fixture is independent of Wolverine's logical claim. Case 14 isolates that specific gap. See [Wolverine idempotency](https://wolverinefx.net/guide/durability/idempotency) for other persistence integrations.
- The experiment covers local database effects inside the configured window. It does not establish behavior for multiple hosts, expired receipts, external payment calls, a process kill or other transaction middleware. The consumer name models a logical subscriber. The fixture supplies its identity and tenant as trusted test data.
- This is a runtime experiment. The installed analyzer and CLI are unchanged. [MQ05](../README.md#messaging-track) covers retry, acknowledgement and dead-letter policy.
