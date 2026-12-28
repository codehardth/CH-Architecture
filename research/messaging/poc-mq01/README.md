# POC-MQ01 · Messaging dependencies and FCIS boundaries

[Results](results/outcomes.md) · [Diagnostics](results/evidence.json) · [Policy](architecture.yaml) · [Cases](cases.yaml)

**สรุป** Core ตัดสินใจและคืนข้อมูลเหตุการณ์ เช่น `OrderConfirmed` ส่วน Shell เรียกใช้ adapter เพื่อจัดการงานภายนอก เฉพาะ Infrastructure ใช้ SDK ของ Broker ได้โดยตรง หาก Core เรียกผ่าน interface ที่ยังระบุปลายทางไม่ได้ ตัวตรวจจะส่งให้คนตรวจต่อ แม้ไม่มีการส่งข้อความจริง การส่งออบเจ็กต์ของ Broker ออกมาจาก adapter ก็ทำให้ Shell ผูกกับ SDK ได้

## What the experiment checks

The default [policy](architecture.yaml) allows Shell to depend on Core and Infrastructure. Infrastructure can depend on Core. Core has no outward layer dependencies. The inspectors examine source in a declared layer, including private methods. They never connect to a broker or execute a probe.

| Rule | Decision | Evidence |
|---|---|---|
| MQ001 | Block | Core invokes a configured SDK member, constructs a provider object or accesses a provider member such as `IChannel.IsOpen`. |
| MQ002 | Block | Core references a provider type, package or method group, or a source dependency violates the layer policy. |
| MQ003 | Block | Shell directly references or uses a configured SDK when broker access is restricted to adapters. |
| MQ001U | Review | Core calls an opaque port, delegate or dynamically selected target, or passes one to a library method such as `ForEach`. These paths may have no messaging effect. |

A block takes precedence over review. One probe may produce several findings. A blocked reference establishes coupling. It cannot establish that a message was sent.

### Example

The same RabbitMQ call resolves to an extension method on `IChannelExtensions` in all three C# compilations.

```csharp
using RabbitMQ.Client;
class Probe {
    void Send(IChannel ch) => _ = ch.BasicPublishAsync("", "orders", new byte[] { 1 });
}
```

| Layer | Default decision | Reason |
|---|---|---|
| Core | Block | MQ002 on `IChannel` and MQ001 on the publish operation |
| Shell | Block | MQ003 on direct SDK use |
| Infrastructure | Pass | This layer owns the broker connection |

In the paired adapter cases, calling `Outbox.Save(id)` from Shell passes. Returning an SDK channel from the adapter and using it in Shell blocks, even when the application never names the SDK package.

## Experiment and evidence

- [Roslyn](Program.cs) checks the declaring assembly of types and bound operations. The locked references cover RabbitMQ.Client, Confluent.Kafka, NATS.Client.Core and its abstractions, Azure.Messaging.ServiceBus, AWSSDK.SQS and MassTransit.Abstractions. The three layer identities are `Shop.Core`, `Shop.Shell` and `Shop.Infrastructure`.
- [TypeScript](inspect.mjs) resolves module paths and signature declarations against amqplib, kafkajs and @nats-io/nats-core. Probes include type-only imports, `import = require`, re-exports, aliases, optional calls, a destructured producer and dynamic imports. An SDK object exposed by the adapter is followed through named, namespace, destructured and re-exported access.
- Both inspectors compile against small synthetic adapter and Core definitions. The SDK types are real. Local functions with broker-like names, immutable events, string operations and a data-only adapter are controls.
- Attributes such as MassTransit's `[EntityName]` count as a reference, so an event that carries one is not data only. An abstract class is treated as a port in both languages.
- Standard library members such as `IReadOnlyList<T>.Count` and `Exception.Message` do not need review. In C#, `IObserver<T>` and `IProgress<T>` still do because they exist to push values to a receiver.
- The [runner](run.py) expands each source across its labeled layers. Only the source, layer and policy reach the inspectors. It compares exact rule sets, verifies source locations and keeps a source hash per probe. The policy control changes only `Shell.broker` to `true`. The reports retain the default findings and record the second result for every change.
- All 147 labeled source/layer pairs matched. The default gave 84 blocks, 15 reviews and 48 passes. Allowing direct SDK access in Shell removed 39 blocks. All 108 other outputs stayed identical. These are fixture counts, not production detection rates.

## Reproduce

Use Linux with .NET SDK 11.0.101, Node 24, npm 11 and Python 3.12.

```bash
cd research/messaging/poc-mq01
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
npm ci --ignore-scripts
python3 run.py --check
```

The runner restores NuGet in locked mode and compares both reports byte for byte. Run `python3 run.py` to regenerate them. To add a probe, give it a unique name, complete source and expected rules for each applicable layer in [cases.yaml](cases.yaml). An empty rule list expects a pass. The runner returns 0 when the experiment matches, including expected blocks and reviews. An invalid policy, compilation failure, incomplete result or evidence mismatch fails the run.

## Limits

This is a standalone fixture experiment. It does not change the installed CLI, inspect arbitrary solutions or enforce every package reference. A layer label is supplied by the harness. Coverage is limited to configured assemblies, packages and the syntax exercised here. Unused references, reflection, indirect wrappers, nested generic types such as `Task<IChannel>`, whole adapter modules passed as values, callbacks inside option objects, other standard library base classes such as `Stream`, type erasure, computed imports and dispatch through dependency injection can hide access. Review can include benign callbacks. The test does not assess message compatibility, transactions, delivery, ordering, retries or idempotency. Those questions belong to the [remaining messaging experiments](../../../ROADMAP.md#messaging-track).
