# POC-MQ02 · Message contracts during rolling deployments

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Scenarios](fixtures.mjs) · [Example contracts](contracts/)

**สรุป** มี 24 กรณีที่ทั้งคู่เวอร์ชันเดิมและคู่เวอร์ชันใหม่อ่านข้อมูลกันได้ แต่เกิดปัญหาเมื่อทยอยอัปเดต ในตัวอย่าง `order.created` ผู้ส่งใหม่เพิ่มฟิลด์ `currency` ซึ่งไม่บังคับ ผู้รับเดิมกำหนด `additionalProperties: false` จึงปฏิเสธข้อความที่มีฟิลด์นี้ ลำดับที่ผ่านในตัวอย่างคืออัปเดตผู้รับทั้งหมดให้เสร็จก่อนเริ่มอัปเดตผู้ส่ง

## One change, four checks

[POC-11](../../fcis/poc-11/README.md) checks an observed SSE or WebSocket message against one AsyncAPI document. MQ02 compares the JSON messages that a producer may emit with those a consumer accepts. It takes separate AsyncAPI 3.0.0 documents for both roles at both revisions.

| Check | Producer | Consumer | Example |
|---|---|---|---|
| Baseline | [v1](contracts/producer-v1.yaml) | [v1](contracts/consumer-v1.yaml) | Pass |
| Producer first | [v2](contracts/producer-v2.yaml) | v1 | Block |
| Consumer first | v1 | [v2](contracts/consumer-v2.yaml) | Pass |
| Target | v2 | v2 | Pass |

Both producer examples omit `currency`. A check limited to those examples would miss this valid v2 message that the v1 consumer rejects.

```json
{
  "headers": { "traceId": "trace-01" },
  "payload": { "id": "ก01", "total": 0, "currency": "THB" }
}
```

The default decision covers deployments in **either order**. If any pair blocks, the overall verdict is block. Inspect the four phases before choosing a sequence. After a producer-first rollout, old messages may still be in the queue when the new consumer starts. Check backlog, replay and rollback separately.

A consumer that adds a subscription before the producer publishes the event receives nothing yet, but nothing breaks. That phase asks for review with the reason `awaiting-producer`. Starting the producer first can lose the earliest events if no queue or subscription exists to hold them.

## Run locally

Use Node 24 and npm 11 on Linux. No broker, account or credentials are needed.

```sh
cd research/messaging/poc-mq02
npm ci --ignore-scripts
npm test
```

Run this example separately. Exit 1 is expected for this deliberately incompatible change. Replace the four files in order to check another producer and consumer.

```sh
node check.mjs contracts/producer-v1.yaml contracts/consumer-v1.yaml \
  contracts/producer-v2.yaml contracts/consumer-v2.yaml
```

| Exit | Decision | Evidence |
|---|---|---|
| 0 | Pass | Every required route exists. Writer schemas are contained in the paired reader schemas under the supported rules. |
| 1 | Block | A subscriber has no matching publisher, or a complete message validates against the writer and fails against the reader. |
| 2 | Check failed | A contract is invalid, incomplete or outside the input profile. The four documents must compile before any compatibility decision. |
| 3 | Review | A new subscription waits for the new producer, a previous subscription disappeared, or containment is unproven and the bounded search found no counterexample. |

A block takes precedence over a review. [check.mjs](check.mjs) prints JSON with each phase, route, decision and any counterexample. A schema mismatch includes the failing section, JSON instance path, schema path and validation keyword.

## Scope and method

- [Contract loader](contracts.mjs) accepts a bounded, trusted JSON profile of AsyncAPI 3.0.0. Use literal channel addresses, an explicit `x-transport` token, named inline messages and explicit local channel and message references in each operation. Provide only `send` operations for a producer and only `receive` for a consumer. Each message must bind once. External references and schema references are rejected before resolution.
- Supply at least one valid example for every sent message. Payloads and optional application headers are JSON objects. A producer that omits the header schema declares that it sends no headers. A consumer that omits it accepts any headers. The reader may omit examples. Ajv validates using strict settings, formats and no coercion.
- [Routing](rollout.mjs) matches each subscribed event by the exact tuple of transport, address and message name. It ignores unrelated publications. Removing a subscription triggers review even if all remaining pairs pass. A new subscription also triggers review while only the new producer publishes the event. If the same release removes another subscription, the missing route still blocks because the event may have moved and left messages behind. Use one pair of services per run. This assumes selective subscriptions and does not model wildcard or competing-consumer routing.
- [Schema comparison](inclusion.mjs) checks writer-to-reader inclusion separately for headers and payload. It accepts identical schemas and handles a conservative subset of objects, required fields, extra fields, arrays, scalar types, enum or const, inclusive numeric ranges and length bounds. An open writer may already put a different type in a newly constrained optional field.
- The comparator checks examples first. When inclusion is uncertain it tries field omission, extra keys, enum values, type changes and boundary values. It checks up to 512 generated candidates per section, at most eight nested levels, with synthesized lengths up to 128. It reports a generated mismatch only when the writer accepts the candidate and the reader rejects it. Changed patterns, combinations and constraints beyond those rules can require review.
- The experiment does not certify arbitrary JSON Schema inclusion, implementation behavior, serializer defaults, event semantics, real broker routing or delivery. It does not modify the installed CLI, the unified gate or MQ01. Transactional outbox and inbox behavior belongs to [MQ03](../../../ROADMAP.md#messaging-track).

## What the fixtures established

All 53 labeled scenarios matched. The harness expected 7 passes, 31 blocks, 5 reviews and 10 invalid inputs. Among the 24 cases where both same-version pairs passed but a mixed pair failed, 11 blocked only producer first, 7 blocked only consumer first and 6 blocked both orders. A generated example exposed an incompatibility missed by the supplied samples in 19 scenarios. These counts describe the fixtures.

[run.mjs](run.mjs) checks each phase, replays each schema counterexample against the matched validators and compares the committed reports byte for byte. Run `npm run bench` to regenerate them after an intentional change. [Additional tests](test.mjs) cross-check positive inclusion decisions across 1,600 schema pairs on a finite value corpus, exercise all four CLI exits and cover invalid inputs, routing identity and precedence.
