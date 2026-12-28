# POC-MQ05 · Retries, acknowledgements and dead letters

[Observed results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](Policy.cs) · [Scenario matrix](Scenarios.cs) · [Wolverine host](Program.cs)

**RabbitMQ ได้รับ ACK แล้ว แปลว่าคลังจองสินค้าสำเร็จหรือยัง?** ขึ้นอยู่กับวิธีรับข้อความ ระหว่างที่เราหยุด handler ไว้ก่อนบันทึกการจอง Inline ยังมีข้อความค้างรับ ACK ส่วน Durable ส่ง ACK แล้วและมีแถว `Incoming` ใน PostgreSQL ขณะที่ Buffered ส่ง ACK แล้วโดยไม่มีแถวในฐานข้อมูล ทั้งสามแบบยังไม่มีรายการจองในจังหวะนั้น

**เมื่อเกิดข้อผิดพลาด** การตั้ง `RetryTimes(2)` ทำให้ handler ทำงานได้รวมสามครั้งโดย RabbitMQ ส่งเข้า Wolverine ครั้งเดียว ส่วนการสั่ง NACK แล้วคืนข้อความเข้าคิวทำให้ตัวนับการส่งซ้ำของ RabbitMQ เพิ่มขึ้น การทดลองตรวจทั้งสองฝั่งเพื่อให้แยกเหตุการณ์เหล่านี้ออกจากกันได้

## Research question

[MQ04](../poc-mq04/README.md) measures duplicate business effects. MQ05 checks **who holds a reservation request while processing is incomplete**, how many times Wolverine invokes the handler and what evidence remains when the request cannot be processed.

The experiment uses Wolverine 7.4.3, PostgreSQL and RabbitMQ with the management plugin. The [policy](Policy.cs) evaluates observed facts independently of the configured exception rules. A retry budget of two is the local hypothesis for this experiment.

| Requirement | Evidence checked |
|---|---|
| Keep a recoverable copy while the handler is blocked | An outstanding delivery on RabbitMQ or a durable inbox record for the same ID when an ACK is observed |
| Retry transient failures at most twice and allow recovery on the last attempt | Count handler invocations, injected faults, broker deliveries and committed reservations independently |
| Isolate permanent failures on the first invocation | Require one matching dead letter, zero effects and the expected consumer settlement |
| Keep the queue usable after exhaustion | Publish a healthy request on the same queue after the failed request settles and require one committed effect |

## Where the message goes

```mermaid
flowchart TD
    In["RabbitMQ delivers"] --> Mode{"Listener"}
    Mode -->|Inline| Hold["Delivery stays unacknowledged"]
    Mode -->|Durable| Save["Inbox row and broker ACK"]
    Mode -->|Buffered| Memory["ACK with only an in-memory copy"]
    Hold --> Try["Invoke handler"]
    Save --> Try
    Memory --> Try
    Try -->|Success| Applied["Commit one reservation"]
    Try -->|Failure| Retry{"Transient and budget left?"}
    Retry -->|Yes| Try
    Retry -->|No| Route{"Configured destination"}
    Route -->|Inline| Rabbit["RabbitMQ dead-letter queue"]
    Route -->|Durable| Postgres["PostgreSQL dead letters"]
```

The diagram shows the two configured error routes. Buffered is a successful request used to expose an ownership gap. The test does not kill a process or claim it observed a lost buffered reservation.

- **Inline** uses a run-specific native RabbitMQ dead-letter exchange. The [broker probe](Broker.cs) checks the original message ID, quantity and a single `x-death` entry with the source queue and reason `rejected`.
- **Durable** uses `UseDurableInbox()` with native RabbitMQ dead-letter queueing disabled. The [storage probe](Storage.cs) checks the same ID, message type, nonempty body and exception type in `wolverine_dead_letters`. A consumer ACK can coexist with a failed reservation.
- **Broker redelivery** uses an AMQP get and NACK with requeue before starting Wolverine. Its first consumer delivery is marked as redelivered. The immediate retries in cases 4–7 each have a single delivery and no broker redelivery.

## Verification

[Program.cs](Program.cs) creates fresh queues and a schema for each run. It publishes persistent requests with mandatory routing and publisher confirms. Those confirms are separate from the consumer ACKs measured through the [RabbitMQ management API](https://www.rabbitmq.com/docs/http-api-reference).

1. Hold the first invocation on each of 14 queues before the [handler](Handler.cs) can commit or throw. Wait for sampled broker counters and read the inbox and effects while the handlers remain blocked.
2. Release the handlers. Wait for terminal database and queue evidence, then publish the two healthy follow-ups. Their counters are deltas from the previous settlement on each queue.
3. Stop the host, check that each queue drained, validate dead letters and match all effects by ID and quantity. Missing evidence, extra deliveries, incorrect outcomes or timeouts fail the run.
4. [Compare](Evidence.cs) the observations with versioned JSON and Markdown. Stable scenario numbers replace random identifiers. The five negative controls must expose exactly their designated problems.

| Control | Deliberate change |
|---|---|
| EarlyAck | Acknowledge while the only pending copy is in memory |
| RetriedPermanent | Retry an invalid request once |
| ShortBudget | Stop after the second failure when a third attempt would succeed |
| ExtraAttempt | Attempt a fourth time |
| LostPoison | Discard an invalid request and ACK it without retaining a dead letter |

## Run locally

Use the [pinned SDK](global.json) and disposable services. Run from `poc-mq05`. The Compose ports bind to loopback. The management API uses the AMQP host, vhost and credentials over local HTTP. The runner provisions and removes its own queues, exchange and schema.

```bash
docker compose up -d --wait
export MQ05_PG='Host=127.0.0.1;Port=35432;Username=mq05;Password=mq05;Database=mq05'
export MQ05_AMQP='amqp://mq05:mq05@127.0.0.1:35678/%2F'
export MQ05_MANAGEMENT_PORT=35679
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
docker compose down -v
```

Injected failures appear in Wolverine logs. A successful run ends with `Verified 16 scenarios, including 5 negative controls and 2 healthy follow-ups.` Use `--write` only to refresh reviewed evidence. Both modes execute the policy checks. The [CI workflow](../.github/workflows/poc-mq05.yml) runs the locked build and comparison.

## Limits

This is one Wolverine host with classic queues, immediate retries and explicitly chosen [dead-letter settings](https://wolverinefx.net/guide/messaging/transports/rabbitmq/deadletterqueues). The checkpoints establish observable states while work is blocked and after settlement. They do not measure the exact instant of an ACK relative to a database commit. Scheduled backoff, process crashes, DLQ replay, clustered brokers and external effects are outside these cases. The product CLI and analyzers are unchanged.
