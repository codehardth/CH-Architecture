# POC-DISC05 · Wolverine and MassTransit discovery

[Results](results/outcomes.md) · [Observations](results/evidence.json) · [Wolverine graph](results/graph.json) · [CI](../../../.github/workflows/poc-disc05.yml)

**แค่เห็นว่า queue เป็น durable เรารู้ได้ไหมว่า consumer บันทึก inbox ด้วย?** ในการทดลองนี้ RabbitMQ แสดงคิว `stock` เป็น durable เหมือนกันทั้งสามครั้ง แต่ Wolverine รายงานโหมด `Inline`, `BufferedInMemory` และ `Durable` ต่างกัน เมื่อเปิด `UseDurableInbox` เราตรวจพบแถวสถานะ `Handled` ใน PostgreSQL ที่ตรงกับ ID ของข้อความที่ handler รับ

อีกกรณีหนึ่งเปลี่ยนจาก `StockHandler` เป็น `ReplacementHandler` โดยคง publisher, exchange และ queue ไว้ตามเดิม ตัวอ่านฝั่งแอปตรวจพบการเปลี่ยน handler และตรวจซ้ำจากโค้ดที่ได้รับข้อความจริงได้ ส่วน MassTransit 8.5.7 ให้ข้อมูล consumer และ queue ได้ แต่หลักฐานที่เก็บยังระบุโหมดบันทึก inbox ไม่ได้ จึงแสดง `UnknownProcessing` เพื่อให้ตรวจต่อ

## What we measured

The [17 deployments](results/outcomes.md) used separate publishers and consumers in disposable RabbitMQ virtual hosts. Seven scenarios ran on both frameworks. Three more exercised Wolverine buffering and PostgreSQL persistence. All 17 publications reached their predicted destinations. The two fanout trials each produced two receipts, for 19 receipts in total. All 14 intentional differences from the corresponding baseline were detected.

The last Wolverine case configured the same PostgreSQL storage but kept the listener `Inline`. It left no inbox row and matched the baseline. Database setup alone does not make a consumer persistent.

```mermaid
flowchart TD
    W["Wolverine runtime"] --> A["Resolved routes and handlers"]
    M["MassTransit observers and bus probe"] --> A
    A --> C["Check one publication"]
    P["Publisher"] --> E["RabbitMQ exchange"]
    E --> T["Temporary observation queue"]
    E --> Q["Application queues"]
    Q --> H["Handler receipts"]
    T --> C
    H --> C
    B["RabbitMQ management API"] --> R["DISC04 routing model"]
    R --> C
    D["PostgreSQL inbox row"] -->|"Durable trial only"| C
```

| Evidence | [Wolverine 7.4.3](WolverineApp.cs) | [MassTransit 8.5.7](MassTransitApp.cs) |
|---|---|---|
| Sender | Runtime service name matched the incoming envelope source | Registered service label, with the incoming source URI checked against the sending bus address |
| Route candidate | `IWolverineRuntime.RoutingFor`, resolved to a RabbitMQ exchange endpoint. The lab confirms that queue, routing key and local queue routes are rejected | `IBusTopology.TryGetPublishAddress` |
| Handler | `HandlerGraph` calls for the contract on a host with one application listener | `IConsumerConfigurationObserver` attached to each receive endpoint |
| Queue | Application listener and `IRabbitMqQueue.IsDurable` | Input address matched to `GetProbeResult()` transport topology, excluding the generated response queue |
| Processing | Runtime endpoint mode. The durable case also required a matching database row | Unknown with this adapter. Queue durability alone cannot establish consumer persistence |

Both adapters resolve two supplied CLR types without a YAML list of routes. Only `Shop.OrderPlaced` is exercised. The `Shop.OrderCancelled` lookup also returns an exchange, but there is no publication witness for it. The [DISC01 projection](Projection.cs) records only verified Wolverine traffic. Schema v1 lacks a MassTransit provider and messaging handler relations, so the [common evidence](results/evidence.json) preserves those details separately. Routing keys use JSON string literals in the graph to represent an empty key unambiguously.

## Replay or inspect evidence offline

Run in `research/discovery/poc-disc05` with the [pinned SDK](global.json) and Python 3.12. These commands need no running services.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
python3 verify_cli.py
```

The offline commands each read one normalized observation from stdin. They emit counts and fixed codes only. The following example compares a replaced handler with its Wolverine baseline and expects exit 1.

```bash
tmp=$(mktemp -d)
python3 -c 'import json; print(json.dumps(json.load(open("results/evidence.json"))[0]))' > "$tmp/base.json"
python3 -c 'import json; print(json.dumps(json.load(open("results/evidence.json"))[4]))' > "$tmp/changed.json"
dotnet run -c Release --no-build -- --inspect < "$tmp/base.json"
dotnet run -c Release --no-build -- --compare "$tmp/base.json" < "$tmp/changed.json"
```

| Exit | [Analysis](Core/Analysis.cs) |
|---|---|
| 0 | Pass for the exercised publication within the measured scope |
| 1 | Block on an observed mismatch or a change from baseline. Known differences remain visible alongside gaps |
| 2 | CheckFailed for malformed data, duplicate identities or incompatible provider or publication contract |
| 3 | Review for incomplete evidence, including an unverified persistent inbox or unknown processing mode |

A comparison reports changes relative to a chosen baseline. A team still decides which changes to approve. The [66 process checks](verify_cli.py) cover input validation, missing evidence, duplications, handler swaps, route coverage and the distinction between queue and application durability.

## Repeat the live study

Use disposable loopback services only. The lab account needs permission to manage virtual hosts. PostgreSQL must allow schema creation. The harness creates and removes its own virtual hosts and a unique PostgreSQL schema for the inbox trial.

```bash
docker compose up -d --wait
export DISC05_AMQP='amqp://disc05:disc05@127.0.0.1:46578/%2F'
export DISC05_MANAGEMENT_PORT=46579
export DISC05_PG='Host=127.0.0.1;Port=46580;Username=disc05;Password=disc05;Database=disc05'
dotnet run -c Release --no-build -- --check
docker compose down -v
```

[Lab](Lab.cs) collects routes before publishing. [Broker](Broker.cs) uses the [DISC04 routing model](../poc-disc04/Core/Routing.cs) on typed broker bindings, including the exchange hop that MassTransit creates. The lab reads the broker before and after the temporary observation queue exists. It verifies the payload ID at the exchange, then checks the sender, ID and concrete handler at every receiver. Fanout receipts must share one message ID. [Study](Study.cs) checks each row against the fixture and the recorded files. Use `--write` only to refresh the synthetic evidence after reviewing expected changes.

## Limits

This is an instrumented host experiment. It needs the composition root, a bounded set of message types and the runtime adapters. It covers one active contract, fanout exchanges, one application listener per worker and one handler per queue. It does not enumerate arbitrary application call sites, prove route coverage beyond the supplied types, or establish exactly-once effects. The database probe checks one handled ID and one unused inbox. It leaves inbox evidence null in other trials. Queue auto-delete and exclusive flags are not compared here. [DISC04](../poc-disc04/README.md) covers them for exported queues. The product CLI and shared discovery schema are unchanged.
