# POC-10 · gRPC contracts for browser clients

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](architecture.yaml) · [29 scenarios](cases.yaml)

**สรุป** การเพิ่ม RPC แบบ client streaming หรือ bidirectional streaming ทำให้ API เดิมยังคอมไพล์ผ่าน แต่เบราว์เซอร์ที่ใช้ gRPC-Web เรียกเมธอดใหม่ไม่ได้ตามเงื่อนไขของชุดทดลองนี้ ส่วนการเปลี่ยนหมายเลขฟิลด์ทำให้ข้อมูลบนสายเปลี่ยน แม้ชื่อและชนิดใน TypeScript ยังเหมือนเดิม

## What the experiment checks

The order API has a unary Get and a server stream Watch. Each scenario starts from [the same proto](orders.proto). The two existing readers consume both calls and select the title. The file also publishes `Orders.Export` and an `Admin` service that neither reader uses. The policy requires every published RPC, in every service of the file, to work with both gRPC-Web clients.

1. Validate the proposal with Buf. Compare it independently under [WIRE, WIRE_JSON and FILE](https://buf.build/docs/breaking/rules/). Record rule IDs and messages. Invalid schemas stop with check-failed. Unexpected tool failures abort the suite.
2. Regenerate Protobuf-ES and [gRPC-Web text](https://github.com/grpc/grpc-web/tree/1.5.0) stubs. Type-check the unchanged [Connect-ES](connect.ts) and [gRPC-Web](web.ts) consumers with strict TypeScript. Declaration internals are skipped. Capture diagnostics against consumer lines.
3. Inspect each RPC descriptor and generated stub path. Test all four method kinds with [instrumented transports](transport.mjs). Stop at fetch or the WebSocket constructor, or verify rejection before dispatch. Inspect text stubs separately. No live browser, server, proxy, CORS, framing or delivery guarantees are tested.
4. Block on a WIRE_JSON finding, a deleted RPC or service, a reader error, changed service identity or unsupported method. Buf reports `RPC_NO_DELETE` and `SERVICE_NO_DELETE` under FILE and not WIRE_JSON, so [blockRules](architecture.yaml) names them explicitly. Review remaining FILE findings. Pass otherwise. These decisions apply only to the declared browser policy. A server-only API could deliberately allow upload streams.

## Results

Six pass, 20 block, one review and two intentionally invalid inputs. Tests pin the full reports, including diagnostics and transport observations.

- Adding Upload or Chat produced no Buf or existing-reader findings. The text generator omitted those methods. Connect-ES 2.4.2 rejected their request streams through its gRPC-Web transport. Its Connect transport attempted WebSocket, which needs a compatible server.
- Deleting or renaming an RPC that no sample reader calls compiled cleanly and raised only a FILE finding. The same held for deleting the Admin service. Adding a new service with an upload stream produced no Buf or reader finding at all. Checking every service caught it.
- Renumbering title broke wire compatibility while both clients still compiled. Widening limit from int32 to int64 broke only the Connect reader at compile time. The gRPC-Web reader still compiled, but in a separate manual check its getter returned a string for a value above 2^53 although the declaration says number.
- Reserving the unused field name and number still raised a FILE finding. Renaming it while preserving json_name triggered a WIRE_JSON name check in Buf 1.76.0. We corrected the initial review expectation for that case and retained the blocking policy.

## Reproduce

Linux x86-64, Node 24, npm, curl and sha256sum. The setup script verifies the pinned upstream generator before installation. The npm generators require their install scripts. Run in this directory.

```bash
npm ci
bash setup.sh
npm test
```

Use `npm run bench` to refresh reports after reviewing fixture changes. This fixture runner validates the suite, so expected blocks count as successful tests. It does not replace the POC-04 project gate.
