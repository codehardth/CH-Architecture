# POC-11 · SSE and WebSocket contracts

ทดสอบจากมุมของ Order server โดยใช้ AsyncAPI กำหนดว่าใครส่ง event ใดได้บ้าง แล้วตรวจข้อมูลที่ถอดจากข้อความจริงด้วย JSON Schema

[39 probes](results/outcomes.md) · [Wire evidence](results/evidence.json) · [Contract](asyncapi.yaml)

| Endpoint | Server action | Event | Data |
|---|---|---|---|
| SSE /events | send | order.created | id, total, placedAt |
| WebSocket /socket | send | order.changed | id, total, placedAt |
| WebSocket /socket | receive | order.subscribe | id |

## Result

7 pass, 23 block, 5 review and 4 expected check failures. The harness checks each verdict **and** reason before comparing the two committed artifacts byte for byte.

Nine blocked captures would pass a weak check that accepts data matching **any** declared schema. Four have an unknown or misplaced name, three reverse direction and two use a payload meant for another message. For example, a valid subscription sent from the server passes its schema but violates the receive operation. The comparator runs only when decoding and routing yield data. This is a fixture count, not a production detection rate.

## Reproduce with Node 24

```sh
cd research/fcis/poc-11
npm ci --ignore-scripts
npm test
printf '%s' '{"event":"order.subscribe","data":{"id":"A1"}}' | node check.mjs asyncapi.yaml ws /socket receive
printf ': heartbeat\n\n' | node check.mjs asyncapi.yaml sse /events send
```

The examples return 0 and 3 respectively. The CLI takes raw bytes on stdin. Supply the observed endpoint and direction independently of the payload. Use 0 for pass, 1 for block, 2 for invalid contract or capture metadata, and 3 for review. The benchmark succeeds when every expectation matches. Run `npm run bench` only to regenerate the committed evidence after an intentional change.

- Five further tests exercise loopback HTTP and WebSocket traffic, all single split points in a UTF-8 CRLF stream, rejection of external references and a changed numeric constraint.
- [AsyncAPI 3.0.0](https://www.asyncapi.com/docs/reference/specification/v3.0.0) is parsed before compiling the local profile. This profile uses explicit channel and message references, named inline JSON object payloads, literal paths, and a CH extension `x-transport`. Ajv checks draft-07-compatible constraints and formats without coercion.
- [SSE](https://html.spec.whatwg.org/multipage/server-sent-events.html) uses the event field (default message) and joined JSON data lines. The benchmark feeds one byte at a time. A heartbeat alone or an unfinished event needs review. So does a block that names an event but has no `data` line, including a misspelled one, because clients drop it without an error. Blocks that only set `id` or `retry` are accepted. Any invalid dispatched event blocks the batch. Invalid UTF-8 is a strict CH violation.
- [WebSocket](https://www.rfc-editor.org/rfc/rfc6455.html) uses one reassembled JSON text message with exactly `event` and `data` in this application. Binary messages are out of contract. The benchmark passes the frame kind separately.

Use bounded captures and trusted specs. This experiment checks observed messages. It does not infer traffic from source code, verify every AsyncAPI feature, replay reconnects, test message ordering, implement authentication or check the WebSocket handshake. No POC-04 gate change.
