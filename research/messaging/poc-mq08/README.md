# POC-MQ08 · Sagas and distributed transactions

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Saga](Saga.cs) · [Business rules](Policy.cs) · [Audit](Invariants.cs) · [CI](../../../.github/workflows/poc-mq08.yml)

**ถ้าเลยกำหนดชำระเงินแล้วจึงได้รับคำตอบว่าตัดเงินสำเร็จ ใครต้องคืนเงิน และจะรู้ได้อย่างไรว่าคืนครบแล้ว?** การทดลองนี้ใช้ Wolverine Saga ประสานงานระหว่างระบบสต็อกและการชำระเงินจำลอง หนึ่งคำสั่งซื้อจองสินค้า 2 ชิ้นและเรียกเก็บเงิน 1,200 เซนต์ แต่ละระบบบันทึกผลในธุรกรรมของตัวเอง

กรณี `timeout-is-decline` จบที่ `Cancelled` แต่ยังมียอดเรียกเก็บ 1,200 เซนต์ ตัวตรวจจึงเทียบสถานะของ Saga กับรายการที่ commit จริงทั้งสองฝั่ง เมื่อเลยกำหนดแต่ยังไม่ทราบผลการชำระเงิน ระบบจะคงสถานะ `Compensating` ไว้ ถ้าพบว่าตัดเงินไปแล้วจึงขอคืนเงินและรอคำยืนยัน

```mermaid
sequenceDiagram
    participant S as Checkout saga
    participant I as Inventory
    participant B as Billing
    S->>I: Reserve 2 units
    I-->>S: Reserved
    S->>B: Charge 1200 cents
    Note over B: Charge commits, reply held
    Note over S: Deadline reached
    S->>I: Release 2 units
    I-->>S: Released
    B-->>S: Charged, late reply
    S->>B: Refund 1200 cents
    B-->>S: Refunded
    Note over S: Cancelled, both balances zero
```

## What the experiment checks

[MQ04](../poc-mq04/README.md) studied duplicate consumer effects and [MQ07](../poc-mq07/README.md) studied write ordering. MQ08 asks whether a workflow with separately committed effects reaches an acceptable business outcome. A refund or release is a new local transaction. The journal preserves the original effect.

| Observation | Required outcome |
|---|---|
| Confirmed sale | Exactly one reservation of two units and one charge of 1,200 cents. |
| Cancelled checkout | Both balances must be zero. A previously confirmed or cancelled order must stay terminal. |
| Deadline with unknown result | Preserve uncertainty. Keep the checkout open for compensation until the missing participant answers. |
| Repeated work | A new transport envelope for the same checkout and operation must preserve the existing effect. |
| Colliding replies | A reply that loses the saga write must be decided again from the new state. |
| Failed compensation | Keep the failure visible. An explicit retry can complete it. A stale failure must not supersede a newer attempt. |
| Foreign payment reply | The subject of the receipt must match the checkout receiving the reply. |

[Invariants.cs](Invariants.cs) examines each recorded state and the corresponding prefix of the participant journal. Its inputs exclude the test's fault setting and expected verdict. **Block** indicates an observed violation. **Review** means a reply or repair is still outstanding. **Pass** requires a balanced cancellation or a backed sale. Missing or inconsistent observations fail verification.

## Architecture and controls

- [Checkout.Decide](Policy.cs) takes values and returns a new state and at most one command. [CheckoutSaga](Saga.cs) adapts that decision to Wolverine 7.4.3. Terminal snapshots are retained so late messages can be checked.
- [Lab.cs](Lab.cs) creates three RabbitMQ queues for checkout, stock and billing. It uses Wolverine lightweight PostgreSQL saga storage, two inline checkout consumers and durable outgoing and incoming endpoints for participant commands. Each run has a unique schema and queue prefix.
- [Participants.cs](Participants.cs) commits a business claim and its journal entry together in a local PostgreSQL transaction. A unique key on checkout and operation protects the business effect across retries. Failure records consume no successful claim. Attempt numbers identify which compensation reply is current. They are excluded from the business claim key.
- The driver reads committed participant responses and sends them through Wolverine in the order specified by [Scenarios.cs](Scenarios.cs). It can hold, repeat or misroute a reply. The foreign reply comes from another checkout with a real recorded charge. Tests wait for persisted checkpoints with a bounded deadline.
- Two cases make a payment reply and the deadline collide. One handler loads the saga and waits while the other commits. Its own write then fails the saga version check with `SagaConcurrencyException`. The retry policy in [Lab.cs](Lab.cs) reloads the saga and decides again. Remove that policy and both cases time out, because Wolverine discards the losing reply. A lost payment reply would leave the charge without a refund.
- One case uses Wolverine `ScheduleAsync` with a two-second delay and fails if the message arrives early. The test driver schedules this deadline. The saga does not arm its own timer, so a production saga must also schedule one when it starts. The other timers use explicit logical ticks to reproduce boundary cases. The restart case stops and rebuilds the host between the participant commit and the payment reply, then reloads the same saga from PostgreSQL.
- [Evidence.cs](Evidence.cs) checks each operation sequence, delta, selected fault, decision, replayed claim and checkpoint against the scenario. Each compensation has a control that accepts a stale failure. The other controls deliberately skip compensation, reopen cancelled work, accept foreign replies, or repeat effects. Unexpected outcomes fail the run.

## Reproduce

Run from `research/messaging/poc-mq08` with the [pinned SDK](global.json). Replay checks the recorded histories and the generated results table without a database or broker. All modes also run [seven synthetic checks](AuditChecks.cs) against the audit itself. These include a premature cancellation followed by an eventual refund.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

For a live run, use [disposable services](compose.yaml) with loopback ports. The PostgreSQL account needs schema creation rights and the RabbitMQ account needs queue configuration, publish and consume rights.

```bash
docker compose up -d --wait
export MQ08_PG='Host=127.0.0.1;Port=38432;Database=mq08;Username=mq08;Password=mq08'
export MQ08_AMQP='amqp://mq08:mq08@127.0.0.1:38678/%2F'
dotnet run -c Release --no-build -- --check
docker compose down -v
```

The live check compares normalized JSON and Markdown with the committed files. Use `--write` to regenerate them after reviewing intended changes. An interrupted process can leave its disposable schema and queues behind.

## Limits

The participants run in one host with separate local commits in one PostgreSQL instance. The payment and stock ledgers are fixtures. The harness controls reply dispatch and explicit retries. It does not measure real payment provider behavior, autonomous recovery of lost replies, cross-database atomicity, concurrent interleavings beyond the two scheduled collisions, hard process crashes or network partitions. A missing reply can remain unresolved indefinitely. Production adoption would require a reconciliation process and an operational owner. The checks cover these fixtures and do not add a rule to the installed CLI.
