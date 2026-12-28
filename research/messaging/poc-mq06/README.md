# POC-MQ06 · Event ownership and service topology

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](Policy.cs) · [Cases](Cases.cs) · [CI](../../../.github/workflows/poc-mq06.yml)

**ใครมีสิทธิ์ประกาศ event และใครควรได้รับ?** การทดลองนี้เทียบกติกาที่กำหนดไว้กับข้อความที่ Wolverine ส่งจริง เส้นทางที่ RabbitMQ ผูกไว้ และบริการที่รับข้อความใน handler ครบทั้งสามด้าน

**ข้อค้นพบจากกรณีที่ 14** ทีมกำหนดให้ Inventory รับ `OrderCreated` และ Analytics รับ `OrderCancelled` แต่ queue ของ Inventory ผูกด้วย `order.*` ทำให้ได้รับทั้งสอง event แม้รายการ binding จะตรงกับที่อนุมัติทุกตัว การตรวจผู้รับแยกตาม event จึงเจอ `ExtraReceiver` ที่การเทียบรายการ binding แบบตรงตัวมองข้าม และเมื่อเทียบ pattern กับ routing key ที่ประกาศไว้ ก็เจอ `UnapprovedRoute` ได้โดยไม่ต้องรอให้มีการส่ง `OrderCancelled` (กรณีที่ 23)

```mermaid
flowchart TD
    Orders -->|order.created| Created["OrderCreated"]
    Orders -->|order.cancelled| Cancelled["OrderCancelled"]
    Created -->|"order.*"| Stock["stock queue"]
    Cancelled -->|"order.cancelled"| Reports["reports queue"]
    Cancelled -.->|"order.* · extra delivery"| Stock
    Stock --> Inventory
    Reports --> Analytics
```

## What is being tested

[MQ02](../poc-mq02/README.md) checks message compatibility and [MQ05](../poc-mq05/README.md) checks delivery failure policies. MQ06 asks whether the right services exchanged the right events. It reuses the order example with small synthetic probes. It does not validate the MQ02 payload schema.

The [fixture](Cases.cs) supplies a declared owner, exact routing key and approved queue, service and binding pattern for each event. Deployment instructions and publication stimuli are separate inputs. Four Wolverine 7.4.3 hosts run in one .NET process against a real RabbitMQ topic exchange.

| Decision | When the experiment returns it |
|---|---|
| Pass | All exercised events match their declarations, bindings and recipients, with no observed cycle. |
| Block | A publisher, event, key, binding or recipient is unauthorized or missing. An approved pattern that matches the key of an event not approved for that queue also blocks. A message retained on a queue with no consumer also blocks. |
| Review | An event in the contract was not exercised, or the observed graph contains a cycle with no blocking finding. |

`UnapprovedRoute` compares each approved binding with every declared routing key, so it needs no traffic. Case 23 uses the rules and bindings of case 14 without publishing `OrderCancelled` and still blocks. It covers declared events only. A broad pattern can still match keys that no contract mentions.

An unobserved event leaves the ownership question open. Two messages from one publishing service still have one owner. A second service publishing the same event raises both `MultiplePublishers` and `WrongPublisher`. Findings take precedence over cycle review, and cycle members stay visible in the report.

## How the observations are collected

1. [Start named hosts](Services.cs) for Orders, Inventory, Billing and Analytics. Each host has one queue, an inline listener and prefetch one. A fifth queue has no listener.
2. [Install each case](Experiment.cs) on a fresh run-specific exchange. Read its queue bindings through the [RabbitMQ HTTP API](https://www.rabbitmq.com/docs/http-api-reference) before and after the probe. A changed snapshot invalidates the run.
3. Publish with [Wolverine topic routing](https://wolverinefx.net/guide/messaging/broadcast-to-topic). An observation queue bound to `#` captures the source header, routing key, message ID and probe body. This keeps publications visible even with no business route. Its binding and receipts are excluded from business findings.
4. Match handler calls by message ID, source and body. A marker sent directly to each listener marks the end of the batch. Read retained messages separately from the idle queue. The runner verifies consumer counts and checks for residual messages.
5. [Check coverage](Evidence.cs) by matching topic patterns against the actual routing keys. A star consumes one word and a hash consumes zero or more. Overlapping bindings to one queue should yield one copy. Missing or duplicate observations fail the experiment before policy evaluation. The policy uses the same [matcher](Topic.cs), so these deliveries also test it against the broker.
6. [Evaluate](Policy.cs) declared rules against observed facts. Compare exact finding codes, subjects and cycle membership with the case expectations. Save stable publication numbers and queue aliases in place of random IDs.

## Which cycles deserve review?

Case 21 exercises three independent publications. The observed graph contains a path back to each of Orders, Inventory and Billing. Analytics receives a copy and has no return path.

```mermaid
flowchart TD
    Orders -->|OrderCreated| Inventory
    Orders -->|OrderCreated| Analytics
    Inventory -->|StockReserved| Billing
    Billing -->|PaymentCaptured| Orders
```

The policy finds strongly connected components by mutual reachability, including self-subscriptions. Only observed handler deliveries create graph edges. Case 22 shows an unauthorized return route that creates a two-service cycle. Its decision is **Block**.

This graph shows possible dependencies. The probes never republish from a handler. Establishing a feedback loop would require causal traces and knowledge of the termination rules.

## Reproduce

Use the pinned [SDK](global.json) from `research/messaging/poc-mq06`. To rerun the policy without a broker, build and replay the saved observations.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --replay
```

Replay uses the current declarations and recomputes the decisions. It cannot establish the current deployed topology. To collect fresh evidence, use the [disposable RabbitMQ service](compose.yaml) with the management plugin.

```bash
docker compose up -d --wait
export MQ06_AMQP='amqp://mq06:mq06@127.0.0.1:45678/%2F'
export MQ06_MANAGEMENT_PORT=45679
dotnet run -c Release --no-build -- --check
docker compose down -v
```

Both checks should print `Verified 23 scenarios. Pass 7, Block 13, Review 3.` CI expects each intentional violation and review to be identified. Use `--write` only to refresh reviewed evidence from a live run. It runs the same case assertions before writing.

## Scope

The broker fixture uses disposable loopback credentials and the same vhost and credentials for the management API. The source header is checked against the known sending host in this controlled lab. It does not establish authenticated publisher identity or broker permissions in production. In case 12 the observation binding keeps the message routable while every business route is missing. AMQP returns for entirely unroutable publications are outside this case.

The experiment covers one topic exchange, direct queue bindings and a fixed set of instrumented services. Competing consumers, exchange-to-exchange routing, time-based drift and automatic discovery across repositories remain outside this study. See [Discovery](../../../ROADMAP.md#architecture-discovery-track) and the [messaging roadmap](../../../ROADMAP.md#messaging-track). The product CLI, schema and analyzer are unchanged.
