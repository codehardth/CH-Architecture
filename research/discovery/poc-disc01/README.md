# POC-DISC01 · Unified architecture discovery model

[Example graph](results/graph.json) · [JSON Schema](graph.schema.json) · [Results](results/outcomes.md) · [Evidence](results/evidence.json) · [CI](../../../.github/workflows/poc-disc01.yml)

**ถ้าเราอ่านข้อมูลจากแอป ระบบตัวตน และ message broker มาเก็บไว้ด้วยกัน จะนำไปตรวจหลายกฎโดยไม่ต้องเขียน YAML ซ้ำทุก endpoint ได้หรือไม่?** การทดลองนี้แยกข้อมูลที่พบออกจากกฎที่ทีมกำหนด แล้วลองเปลี่ยนกฎเจ้าของ event บนกราฟเดิม ผลตรวจเปลี่ยนจาก `Pass` เป็น `Block` โดยข้อมูลที่ค้นพบยังเหมือนเดิมทุกไบต์

ตัวอย่าง `GET /api/orders` เก็บทั้ง handler, resource, policy ของกลุ่ม และ policy เฉพาะ endpoint ส่วน Keycloak มี role ชื่อ `order.read` อยู่สอง client กราฟเก็บเป็นคนละรายการ และยังไม่สรุปว่า role ใดให้สิทธิ์เรียก API จนกว่าจะมีหลักฐานการจับคู่และการบังคับใช้

## What was measured

[Messaging.cs](Messaging.cs) reads only the observation part of each [MQ06 case](../../messaging/poc-mq06/results/evidence.json). The harness serializes the graph, reads it back and reconstructs the publications, bindings and receipts from graph values alone. It then runs the original [MQ06 policy](../../messaging/poc-mq06/Policy.cs) with the original contracts.

- All 23 cases retained 33 publications, 36 bindings and 37 receipts in total. Comparisons include routing keys, queue names, retained messages, findings, edges and cycle membership.
- MQ06 reproduced 7 Pass, 13 Block and 3 Review decisions. Twelve blocked cases had complete discovery evidence. The remaining blocked case had no observed business binding and raised `EmptySource` for RabbitMQ.
- The [46 model checks](results/outcomes.md#model-and-input-checks) cover conflicts, missing evidence, authorization evidence, provider scope, wrong source locations, identity collisions, contract independence, strict parsing and normalization. Each input permutation and a second copy of every fact produce the same canonical output.

```mermaid
flowchart TD
    A["ASP.NET Core route metadata"] --> G["ch.discovery/1 graph"]
    K["Synthetic Keycloak projection"] --> G
    M["Recorded MQ06 observations"] --> G
    G --> Q["Evidence quality"]
    G --> S["Reconstructed MQ06 observations"]
    S --> P["MQ06 policy"]
    C["Expected event contracts"] --> P
```

## Model

A dataset is one bounded observation context. Keep different environments and MQ06 cases in separate documents. Within a dataset the identity is the case-sensitive tuple `(kind, scope, name)`. Endpoint names include the HTTP method. Client role scopes encode realm and client separately. The example deliberately shares one service alias between the web and messaging fixtures.

Each fact contains a subject, relation, optional target and origin. `Exists` declares an entity. `UsesDefaultPolicy`, `Anonymous`, `NoAuthorizationMetadata` and `Retained` record flags. Other relations have typed targets as defined in [Model.cs](Core/Model.cs). The example graph has 24 entities, 26 distinct relations or flags and 54 source observations. Multiple origins can support one claim. Exact duplicates collapse. Conflicting observations remain available for review.

`expected` lists the providers a dataset should cover, so an application without Keycloak or messaging can still be complete. `Complete` never extends beyond that list. The inspector prints it with every result, and whoever owns the policy must review it. Removing a provider from the list also removes the warning that its evidence is missing.

Every endpoint must state its authorization evidence as a named policy, the default policy, anonymous access or no metadata. An endpoint that states none is `Review` with `UnknownAuthorization`, because the adapter may not have collected it. `NoAuthorizationMetadata` means the route carried none. A fallback policy could still protect it, which DISC02 will examine.

| Input | What the adapter reads | Source location |
|---|---|---|
| [Minimal API](WebSample.cs) | Actual ASP.NET Core metadata for three mapped routes, built in memory without starting a server | Fixture annotations capture source lines with `CallerLineNumber` |
| [Keycloak sample](fixtures/realm.json) | A synthetic realm, two clients, three client roles and one sample identity | JSON Pointer into a restricted fixture. Extra fields such as client secrets are rejected |
| [RabbitMQ](../../messaging/poc-mq06/README.md) | Recorded queue bindings and retained messages | JSON Pointer into the MQ06 observation |
| [Wolverine](../../messaging/poc-mq06/Services.cs) | Recorded publications and consumer receipts | JSON Pointer into the MQ06 observation |

`Observed` means directly recorded in the specified input. An `Inferred` claim requires review until there is direct support for that same claim. Confidence describes the evidence available in this fixture. It conveys no probability or guarantee of runtime enforcement.

[Assessment.cs](Core/Assessment.cs) checks declared references, single-target relations, delivery status, authorization evidence, coverage of the expected providers and whether each provider can report the fact attributed to it. RabbitMQ, for example, cannot report which handler serves an endpoint. The Core project references CH.Purity as a build-time analyzer. File access, framework metadata and JSON normalization live in the executable.

## Reproduce

Use a full checkout with the [pinned .NET SDK](global.json). From `research/discovery/poc-disc01` run the following commands. No broker, identity provider, database or credentials are needed.

```bash
dotnet restore Disc01.csproj
dotnet build Disc01.csproj -c Release --no-restore
dotnet run -c Release --no-build -- --check
dotnet run -c Release --no-build -- --inspect results/graph.json
```

The independent schema and CLI tests use Python 3.12 in a virtual environment.

```bash
python3 -m venv /tmp/ch-disc01
/tmp/ch-disc01/bin/python -m pip install jsonschema==4.26.0
/tmp/ch-disc01/bin/python verify_cli.py
```

| Inspector exit | Quality | Meaning |
|---|---|---|
| 0 | Complete | The fixture has structurally complete evidence. Evaluate application policies separately. |
| 3 | Review | An expected provider is missing, empty, unavailable or partial, an unexpected one reported, or a claim remains inferred, unresolved, unstated or ambiguous. |
| 2 | CheckFailed | An invalid document, impossible relation, fact from the wrong provider or inconsistent coverage prevents a reliable assessment. |

`--check` validates the expected outcomes of all fixtures, including intentional failures. [Locations.cs](Locations.cs) resolves source lines and pointers against the checked-in inputs and requires each one to show the recorded route, role or message. The check also compares the schema, sample graph and reports. `--write` regenerates them after a reviewed change. `--inspect` checks syntax and graph semantics without opening any paths named in the input. Schema validation covers the document structure. The inspector also checks reference integrity, allowed relation types and evidence quality.

## Boundaries and next experiments

This is a small in-memory research model. The checker scans repeated arrays for clarity and has no scale benchmark. Locations are fixture-relative and can change when source lines move. `--inspect` cannot tell whether a location shows the recorded value, because it opens no files. The realm adapter expects the checked-in projection shape only. Use synthetic or already redacted inputs. DISC01 performs no live Keycloak or RabbitMQ queries and provides no general secret scrubber.

A delivery is identified by publication number and queue. The MQ06 adapter rejects a second receipt of one publication on the same queue instead of merging the two. Counting redelivered or duplicated messages, as MQ10 plans to do, needs an attempt number in that identity. The web sample stops on role lists, authentication schemes and inline policies instead of recording part of them.

[DISC02 and DISC03](../../../README.md#architecture-discovery-track) will extend route and realm collection. Effective authorization, policy-to-role matching, convention defaults and scoped exceptions remain separate research questions. The installed CLI is unchanged.
