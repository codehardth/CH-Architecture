# POC-MQ03 · Transactional outbox and inbox

[Results](results/outcomes.md) · [State snapshots](results/evidence.json) · [Pipeline](pipeline.py) · [Scenarios](run.py)

**ปัญหาที่ตรวจ** เมื่อบันทึกคำสั่งซื้อสำเร็จแล้วโปรเซสหยุดก่อนส่งข้อความ ฝั่งคลังสินค้าอาจไม่รู้ว่ามีคำสั่งซื้อ ในทางกลับกัน หากส่งสำเร็จแล้วหยุดก่อนบันทึกสถานะ ระบบอาจส่งซ้ำได้ การทดลองนี้ใช้ PostgreSQL และ RabbitMQ จริงเพื่อตรวจว่าคำสั่งซื้อกับรายการรอส่งบันทึกพร้อมกัน และการจองสินค้ากับหลักฐานการรับข้อความอยู่ใน transaction เดียวกัน

**ผลสำคัญ** เมื่อหยุด Relay หลัง RabbitMQ ยืนยันการรับข้อความแต่ก่อนบันทึกสถานะส่งสำเร็จ ฝั่ง Inventory ได้ข้อความสองครั้งแต่จองสินค้าเพียงครั้งเดียว เมื่อแยกการจองออกจาก Inbox แล้วหยุดก่อนบันทึกหลักฐาน ระบบจองซ้ำเป็นสองครั้ง

## Where the commits happen

The [MQ02 producer](../poc-mq02/contracts/producer-v2.yaml) supplies the order example, application headers, route and event name. A fresh direct exchange and durable queue carry persistent JSON messages. Inventory validates the delivery against the [MQ02 consumer](../poc-mq02/contracts/consumer-v2.yaml) before changing state. The stable event ID travels in the AMQP message ID property.

```mermaid
sequenceDiagram
    participant O as Orders
    participant P as Orders DB
    participant R as Relay
    participant Q as RabbitMQ
    participant I as Inventory
    O->>P: Begin, insert order and outbox
    O->>P: Commit both rows
    R->>P: Lock pending row
    R->>Q: Publish with stable ID
    Q-->>R: Publisher confirm
    R->>P: Mark sent and commit
    Q->>I: Deliver with manual ACK
    I->>I: Begin and insert inbox receipt
    alt New ID
        I->>I: Reserve one unit
    else Same ID and content
        I->>I: Skip reservation
    end
    I->>I: Commit inventory transaction
    I-->>Q: ACK
```

The diagram shows one possible sequence. RabbitMQ can deliver before the relay commits its sent marker. The [additional tests](test_boundary.py) exercise exactly that order. Orders and Inventory use separate PostgreSQL schemas and connections on one server. The consumer's inbox is keyed by message ID in its own schema. A different payload or header set under the same ID raises an error and remains unacknowledged.

| Boundary | What happens if the process dies |
|---|---|
| Before the order commit | Both rows roll back. Retrying the same order can safely recreate them. |
| After the order commit | The outbox remains pending even without a broker connection in the producer. |
| After broker confirmation, before the relay commit | The broker has a copy and the relay can publish another. Both deliveries carry the same message ID. |
| Before the inventory commit | Receipt and reservation roll back together. RabbitMQ requeues the unacknowledged delivery. |
| After the inventory commit, before ACK | RabbitMQ redelivers. The existing receipt prevents another reservation. |

## Reproduce

Use Linux, Python 3.12, Docker Compose and a full checkout. Run from this directory. The [Compose file](compose.yaml) uses disposable credentials and loopback ports 15432 and 15678. Use isolated test resources. The worker deliberately terminates itself at named checkpoints.

```sh
cd research/messaging/poc-mq03
python3 -m venv .venv
source .venv/bin/activate
python -m pip install -r requirements.txt
docker compose up -d --wait
export MQ03_PG='postgresql://mq03:mq03@127.0.0.1:15432/mq03'
export MQ03_AMQP='amqp://mq03:mq03@127.0.0.1:15678/%2F'
export MQ03_RABBIT_CONTAINER="$(docker compose ps -q rabbit)"
python -m unittest -v
python run.py --check
docker compose down -v
```

The runner calls `rabbitmqctl list_queues` inside the specified RabbitMQ container. For a native broker, leave `MQ03_RABBIT_CONTAINER` unset and run with `rabbitmqctl` on PATH and access to the same broker. The [CI job](../../../.github/workflows/poc-mq03.yml) passes the ID of its disposable RabbitMQ 4 service alongside the PostgreSQL 17 connection.

Use `python run.py --write` to regenerate the reports after an intentional change. A matching replay returns 0, including all expected blocks. A failed check, unreadable or mismatched MQ02 contract, or stale evidence returns 2. Run `python -m unittest -v test_runner` for checks that need no live services.

## How to read the evidence

- Each scenario creates two unique schemas, an exchange and a queue. Cleanup drops only that scenario's objects. A separate [worker](worker.py) prints its checkpoint and sends itself SIGKILL. The runner verifies the checkpoint and exit signal. Two cases instead trigger a PostgreSQL CHECK violation. Another removes a binding so an unroutable mandatory publish must leave the row pending.
- The runner reads committed rows through separate sessions. Each broker snapshot must show the expected ready count and zero unacknowledged deliveries together. A passive queue declaration alone can report zero while a dead consumer still owns a delivery. The runner polls for up to five seconds for requeue and fails if the queue is missing or the counters do not settle.
- After recovery the runner checks order IDs, message IDs, headers, payloads, receipt counts, units, broker redelivery flags and the expected state. Each reservation is one unit. There is deliberately no uniqueness constraint on reservations that could mask a broken inbox.
- The [23 scenarios](results/outcomes.md) produced 17 reference passes and 6 expected blocks. The six controls commit the order alone, publish before commit, mark sent before publish, ACK before commit, commit the receipt alone or commit the effect alone. In the early-publication case a later retry leaves a healthy final state. The snapshot at the crash still proves that the broker held an event for an uncommitted order.
- The [JSON evidence](results/evidence.json) distinguishes duplicate publications from broker redelivery. In `broker-confirmed` the relay publishes twice. In `inventory-committed` the broker returns the original unacknowledged delivery. Each path ends with one reservation. The replay compares both evidence files byte for byte.

## Limits

This is a standalone experiment with one order per scenario, one relay and one consumer. It demonstrates local atomicity with repeatable delivery for the tested failures. It makes no exactly-once delivery guarantee. The database and broker stay running. The experiment does not cover a broker or database outage, ambiguous network timeouts, arbitrary external effects, multi-worker races or inbox retention. The relay holds a row lock while awaiting a confirm. Throughput and lock contention need separate measurements.

[MQ04](../../../ROADMAP.md#messaging-track) extends this work to concurrent deliveries and deduplication. MQ05 covers retry and dead-letter policy. [DB06](../../../ROADMAP.md#database-track) covers the broader transaction study. The installed analyzer and CLI are unchanged.
