# POC-MQ07 · Ordering and concurrency

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](Policy.cs) · [Scenarios](Scenarios.cs) · [CI](../../../.github/workflows/poc-mq07.yml)

**เมื่อ consumer หลายตัวรับ event ของคำสั่งซื้อเดียวกัน เราจะป้องกันไม่ให้ระบบบันทึกการจัดส่งก่อนการชำระเงินได้อย่างไร?** ชุดทดลองใช้ Wolverine กับ RabbitMQ และตรวจผลที่ commit ใน PostgreSQL แยกตาม `OrderId` โดยกำหนดให้ 1 คือ `OrderCreated`, 2 คือ `OrderPaid` และ 3 คือ `OrderShipped`

เมื่อพัก worker ที่กำลังรับการชำระเงินไว้ อีกตัวสามารถรับการจัดส่งแล้วเขียนผลก่อน ทำให้ได้ `1 → 3 → 2` การตรวจ version แล้วข้ามข้อความที่มาก่อนเวลาทำให้เหลือ `1 → 2` วิธีที่ผ่านกรณีนี้คือเก็บข้อความแยกตาม order และ version แล้วเขียนผลเฉพาะ version ถัดไป เมื่อ version 2 มาถึงจึงประมวลผล 2 และ 3 ตามลำดับ

```mermaid
sequenceDiagram
    participant W1 as Worker A
    participant DB as PostgreSQL
    participant W2 as Worker B
    Note over W1,W2: Order A is at version 1
    W1->>W1: Pause payment before staging
    W2->>DB: Store shipment at version 3
    DB-->>W2: Still at 1, waiting for 2
    W1->>DB: Store payment at version 2
    W1->>DB: Advance 1 to 2 and record payment
    W1->>DB: Advance 2 to 3 and record shipment
```

## Experiment

[MQ04](../poc-mq04/README.md) tested repeated consumer effects. [MQ05](../poc-mq05/README.md) distinguished handler retries from broker redelivery. This experiment asks whether **distinct versions** commit once in the required order for each key. The second key can progress during a pause on the first.

[Lab.cs](Lab.cs) publishes persistent messages with publisher confirms to disposable RabbitMQ classic queues. [Consumers.cs](Consumers.cs) runs Wolverine 7.4.3 inline listeners with prefetch 1 per consumer. The test waits for passive queue declarations to confirm consumer counts. The competing listeners use separate hosts in the same process. Five restart cases use a separate process for the interrupted consumer.

The normal fixture publishes one version and waits for the effect before sending the next. The reversed fixture deliberately publishes 1, 3, 2. Other schedules use explicit barriers to force overlap. A timeout fails the run. No sleep determines which payment wins.

| Strategy | Action at the database | Risk under test |
|---|---|---|
| Blind | Write any incoming version and append its effect. | A late write can regress state or repeat a payment. |
| ReadThenWrite | Read the predecessor and write unconditionally if it matched. | Two workers can both read version 1. |
| SkipGap | Require the predecessor on the read and the SQL update, then finish without saving a future event. | An early shipment may disappear. |
| Sequenced | Store a unique slot per order and version. Repeatedly apply the next contiguous slot using a conditional update. | Missing predecessors, competing updates and conflicting payloads need separate evidence. |

[Store.cs](Store.cs) commits a slot before attempting to drain the order. An identical replay re-enters the drain loop. A changed event name or units for an occupied slot records a conflict and preserves the original. For a slot at version `v`, the conditional update requires the persisted version to equal `v - 1`. The version update and the effect insert share a transaction. A lost compare-and-swap (CAS) causes a fresh read.

The order row is locked by each update before its journal entry gets a sequence number. This makes the journal a per-order write history for committed transactions. Sequence numbers across unrelated orders have no ordering significance. The journal allows duplicates so that a broken control remains visible.

## Evidence and policy

[Policy.cs](Policy.cs) takes an explicit strategy, observed consumer count and materialized database history. [Evidence.cs](Evidence.cs) independently checks the expected verdict, exact committed versions, pending slots and intermediate state. The configuration check uses the selected strategy and queue counts. Automatic discovery of arbitrary application code remains in the [Discovery roadmap](../../../ROADMAP.md#architecture-discovery-track).

- **Block** on incorrect order, repeated or missing effects, conflicting replays, inconsistent state or work that should already have drained.
- **Review** a pending gap or a clean trace with a known unsafe strategy. A two-consumer trace can complete in order even when unconditional writes remain possible.
- **Pass** requires the complete guarded lifecycle on this fixture.
- **CheckFailed** represents missing consumer evidence. The harness also fails on a timeout, unexpected worker, leftover delivery, mismatched checkpoint or changed snapshot.

The live schedules cannot reach missing consumer evidence, inconsistent state or stalled work while the store behaves correctly. Six explicit histories check those outcomes at the start of `--replay`, `--check` and `--write`.

The retry case injects one exception and pauses the Wolverine retry before the write. The recovery cases publish a payment once, terminate a child inside the handler and wait until the queue again has one ready message and zero consumers. The replacement must receive the original envelope ID and payload. The parent publishes no replacement payment. Exit codes 71, 73 and 72 identify a stop before writing, after staging and after committing the effect respectively. Exit code 74 stops after version 2 commits while an acknowledged version 3 still waits. Only the redelivered payment can then finish the order, so a handler that returns early for an applied version would leave version 3 stalled.

## Reproduce

Run from `research/messaging/poc-mq07` with the [pinned .NET SDK](global.json). The first three commands replay recorded observations without starting the broker or database.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

For a live run, use [the disposable services](compose.yaml) with Docker Compose. The database user needs permission to create a schema. The broker user needs permission to declare, consume, publish and remove queues. Use test resources only.

```bash
docker compose up -d --wait
export MQ07_PG='Host=127.0.0.1;Port=37432;Database=mq07;Username=mq07;Password=mq07'
export MQ07_AMQP='amqp://mq07:mq07@127.0.0.1:37678/%2F'
dotnet run -c Release --no-build -- --check
docker compose down -v
```

Expected `RetryPayment` errors appear in the Wolverine logs. The live check exits successfully only when the expected controls are detected and the normalized report matches the committed JSON. Use `--write` to regenerate the evidence after reviewing changes. Every live run uses a new schema and queue prefix. A forcibly interrupted parent may leave disposable resources behind.

## Limits

This fixture assumes one producer-assigned version per event with a known three-step lifecycle. It checks database effects. External payment calls, broker outages, distributed partition assignment and automatic repair of permanently missing events are outside the experiment. The join case adds a competing RabbitMQ consumer to an existing queue. The restart cases test reassignment after a disconnect. The experiment makes no claim about partition rebalancing. Staged slots are retained for the run. A production design would also need a retention policy, gap monitoring and a recovery trigger if no further delivery arrives.

Wolverine 7.4.3 also ships its own ordering tools: `ListenWithStrictOrdering`, [partitioned sequential messaging](https://wolverine.netlify.app/guide/messaging/partitioning) with sharded RabbitMQ queues, and `ResequencerSaga` for numbered messages. None of them is tested here, so these results do not show that a custom staging table is necessary. The custom table shows what the database must enforce when deliveries overlap or arrive out of order.
