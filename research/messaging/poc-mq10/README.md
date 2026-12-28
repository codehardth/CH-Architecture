# POC-MQ10 · Failure injection and recovery

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](Core/Recovery.cs) · [Controls](Checks.cs) · [CI](../../../.github/workflows/poc-mq10.yml)

**เมื่อ worker หยุดกะทันหัน ใครยังมีสำเนาข้อความ และการจองสินค้าเกิดขึ้นจริงกี่ครั้ง?** เราหยุด process ของ Wolverine ตอนที่ handler ทั้ง 21 ตัวกำลังทำงาน จากนั้นหยุด RabbitMQ รับงานใหม่เข้า outbox แล้วเปิด broker กับ worker กลับมา ก่อนทดสอบ replay ด้วย ID เดิมและ ID ใหม่

**กรณีที่ 11 และ 13** ทั้งสองกรณีใช้ Durable และ commit การจองก่อน worker หยุด เมื่อเริ่มใหม่ Wolverine กู้ข้อความจาก inbox ได้ทั้งคู่ กรณีที่ 11 ไม่มีตัวกันซ้ำจึงจองซ้ำทันที ส่วนกรณีที่ 13 บันทึกสิทธิ์ทำรายการตามรหัสงานจองใน transaction เดียวกับการจอง จึงยังมีการจองเพียงครั้งเดียวแม้ส่งซ้ำด้วย ID ใหม่

**กรณีที่ 14** บันทึกรหัสงานว่าเคยทำแล้วก่อนจองสินค้า เมื่อกู้ข้อความได้ handler จึงข้ามงานนั้น แม้ inbox แสดง `Handled` แต่ยอดจองเป็นศูนย์ตลอดทั้งการ restart และ replay ทั้งสองรอบ

## Experiment

[MQ03](../poc-mq03/README.md) isolated transaction boundaries. [MQ04](../poc-mq04/README.md) compared deduplication strategies. [MQ05](../poc-mq05/README.md) sampled ACKs while handlers waited. Here a separate Wolverine 7.4.3 process dies while work is in flight. The lab observes recovery before it permits any operator replay.

One order requests two units. A second order requests three units during the outage. Each case has its own queue and order IDs. The same PostgreSQL schema and durable queue names survive both worker lifetimes.

| Evidence for the original request | At worker death | After automatic recovery |
|---|---|---|
| Inline | RabbitMQ still holds the delivery without an ACK | RabbitMQ redelivers all seven requests |
| Durable | RabbitMQ has the ACK. PostgreSQL has an `Incoming` row | Wolverine runs all seven from the inbox and marks them `Handled` |
| Buffered | RabbitMQ has the ACK. There is no durable inbox row | None of the seven original handlers runs again until an explicit replay |

```mermaid
flowchart TD
    K["Kill worker at a measured boundary"] --> I["Unacknowledged in RabbitMQ"]
    K --> D["ACK with durable inbox"]
    K --> B["ACK with memory buffer"]
    I --> Q["Queue returns seven deliveries"]
    Q --> R["Stop and start RabbitMQ"]
    O["21 new orders in PostgreSQL outbox"] --> F["Publish after broker recovery"]
    R --> F
    F --> W["Start replacement worker"]
    D --> W
    B --> M["Only prior business commits survive"]
    M --> C["Count committed effects"]
    W --> C
    C --> P["Replay identical ID, then new ID"]
```

### Failure boundaries and controls

- `BeforeCommit` holds the transaction open after the effect insert. A second connection records that the handler is parked. The worker dies before the transaction commits.
- `AfterCommit` waits after the business commit and before returning to Wolverine. A restarted handler can repeat an already committed effect.
- `ClaimOnly` deliberately commits an operation claim in isolation. The worker dies before it can create an effect. Each listener has this broken control.
- `None` skips the application claim. `Envelope` uses the transport ID. `Operation` uses the reservation order identity, independent of transport ID. Each claim has a unique constraint within the case. Except for the broken control, the claim and effect share a transaction.

Each listener has three guards at each of two transaction boundaries plus one broken control. The 21 cases share one outage. They measure specific schedules and provide no reliability estimate.

### How to read the results

Five cases maintained one reservation at every recovery checkpoint. Six had zero reservations at the first restart. Replaying the original envelope repaired the three buffered pre-commit cases, but all three isolated claims continued to suppress the reservation. Two unguarded cases had already duplicated it at restart. The other failures appear later during replay. All 21 follow-up orders produced one reservation each.

A pass belongs to one crash point. Compare both transaction boundaries before choosing a listener. `Operation` passes at both with Inline (3 and 6) and Durable (10 and 13). Buffered passes in case 20 only because the reservation was already committed. The same handler in case 17 lost the work when the worker died before the commit.

The [Core](Core/Recovery.cs) receives broker and database measurements only. A missing or duplicate effect at recovery still blocks if a later replay changes the total. A pending inbox requires review, and blocks if that work is later marked `Handled` without a reservation. A replay that never reached a handler also requires review, because an unchanged total then proves nothing. The same ID is exempt when the durable inbox already holds it. Contradictory evidence fails the check. [Checks.cs](Checks.cs) independently asserts each expected checkpoint, finding and verdict plus 35 controls with altered evidence. Intentional blocks are successful test outcomes.

## Reproduce

Use Linux with the [pinned .NET SDK](global.json). From `research/messaging/poc-mq10`, replay stored measurements without running any infrastructure.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

**The live test kills its own child process and stops the RabbitMQ application for the entire node.** Use only the dedicated [Compose fixture](compose.yaml) or the isolated CI services. The runner checks the loopback addresses and verifies that the control target lists its unique queue before stopping it.

```bash
docker compose up -d --wait
export MQ10_PG='Host=127.0.0.1;Port=40432;Username=mq10;Password=mq10;Database=mq10'
export MQ10_AMQP='amqp://mq10:mq10@127.0.0.1:40678/%2F'
export MQ10_MANAGEMENT_PORT=40679
export MQ10_RABBIT_CONTAINER="$(docker compose ps -q rabbit)"
dotnet run -c Release --no-build -- --check
docker compose down -v
```

Use `--write` only to regenerate both reports after reviewing a changed expectation. Native Linux test runners can use a dedicated node named `mq10@localhost` with `RABBITMQ_NODENAME=mq10@localhost`, `MQ10_RABBIT_CONTAINER=native-mq10` and the matching `rabbitmqctl` on PATH.

## Measurement limits

- [Lab.cs](Lab.cs) waits for committed markers and independently sampled RabbitMQ counters, kills the child with SIGKILL and verifies exit 137. It checks that consumers are gone and pending broker deliveries have returned before the outage. A timeout fails the test.
- [Broker.cs](Broker.cs) calls `stop_app`, confirms the AMQP connection cannot be established and calls `start_app` in cleanup. This is a controlled application outage on a single RabbitMQ node. It does not simulate a host power failure, storage loss or a network partition.
- [Store.cs](Store.cs) holds the follow-ups in a small test outbox. The relay uses persistent messages, mandatory routing and publisher confirms. The database stays available. The experiment measures pending work and final effects, without measuring recovery time or testing Wolverine's outgoing persistence.
- [Worker.cs](Worker.cs) uses Solo mode with one replacement process, prefetch one and a ten-minute handled-message retention period. The replay occurs within that period. A startup sweep may log that a listener is still unavailable. The check waits for actual handler commits, terminal inbox rows and drained queues.
- The business effect is local to PostgreSQL. Remote side effects, multiple tenants, altered payloads and replays after retention expiry need separate tests. The product CLI and analyzer rules are unchanged.
