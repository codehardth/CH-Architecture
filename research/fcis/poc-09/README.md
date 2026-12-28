# POC-09 · REST contract compatibility

[Results](results/outcomes.md) · [Detailed findings](results/evidence.json) · [Scenarios](cases.yaml) · [Baseline OpenAPI](contract.yaml) · [Consumer](consumer.ts)

**สรุป** ทดลองแก้สัญญา REST ของระบบสั่งซื้อแล้วตรวจสามทาง ได้แก่ เทียบ OpenAPI เดิมกับใหม่ คอมไพล์โค้ดผู้ใช้ API รุ่นเดิมกับชนิดข้อมูลที่สร้างใหม่ และตรวจตัวอย่าง JSON ทั้งขาเข้าและขาออก วิธีเหล่านี้พบปัญหาคนละแบบ เช่น เปลี่ยน operationId แล้ว client คอมไพล์ไม่ผ่าน หรือเพิ่มยอดสั่งซื้อขั้นต่ำแล้วคำขอเดิมใช้ไม่ได้แม้ TypeScript ยังผ่าน

## Three independent signals

The [policy](architecture.yaml) pins a v1 order contract, a TypeScript client, two request examples, two valid baseline responses and a watched response property. Each [scenario](cases.yaml) starts from a fresh copy. The client source never changes. The reports include hashes of the baseline, every valid revision and the client.

1. **Contract diff.** Validate both 3.0.3 documents with Swagger Parser and reject duplicate operation IDs and external references. Run [oasdiff breaking](https://www.oasdiff.com/docs/breaking-changes) on local JSON documents. Errors block. Warnings follow the policy. This covers paths even when the sample consumer does not call them.
2. **Source compatibility.** Use [openapi-typescript](https://openapi-ts.dev/node) to regenerate provider declarations per revision. Type-check the same [consumer](consumer.ts) against each one in strict mode. The unchanged baseline must compile. The client builds orders with and without an optional note, reads an order by ID and expects a two-case status union.
3. **Example compatibility.** Validate old requests against the new POST schema. For each supplied candidate response, first check that it satisfies the candidate schema and then that the v1 reader accepts it. The client can keep accepting an old response that a newer server no longer produces. The runner therefore does not require every old response to remain valid output for a new provider.

The verdict also checks the optional `tracking` field watched by policy. The runner repeats that decision without the watch to isolate its impact. Invalid inputs and incomplete checks never count as passes.

## What the 30 scenarios showed

The fixture suite expected 8 passes, 17 blocks, 1 review and 4 failed checks. All matched. Among the 26 valid candidates, 15 had diff findings, 12 failed client compilation and 11 had JSON findings. These sets overlap.

| Change | What caught it |
|---|---|
| Rename operationId without changing the HTTP path | TypeScript TS2339 on the old operations lookup |
| Raise the minimum amount from 1 to 3 | oasdiff and the original request with amount 2. The TypeScript type remains number |
| Remove /reports | oasdiff, even though the sample client never uses that route |
| Return a string amount under the unchanged contract | The supplied response violates the provider schema |
| Remove optional tracking | Policy sends the change to review even though the consumer still compiles |
| Add rejected as a possible status | oasdiff, the client's narrower union and an example rejected by the old reader |

## Reproduce

Use Linux with Node 24.24.0 and npm 11.21.3. The lockfile includes the platform-specific oasdiff executable. Keep optional packages enabled.

```bash
cd research/fcis/poc-09
npm ci --ignore-scripts
npm test
node run.mjs --candidate contract.yaml
```

Run `npm run report` to regenerate the two reports. The suite succeeds when all expected outcomes match, including deliberate failures. Candidate mode checks one local revision of the sample API and writes JSON. Append `--response sample.json` for a proposed POST /orders 201 JSON response. Exit codes are 0 pass, 1 block, 2 check-failed and 3 review.

## Limits

This pilot covers a local [OpenAPI 3.0.3](https://spec.openapis.org/oas/v3.0.3.html) contract and a specific client. The JSON check targets the POST request and 201 response using the subset of schema keywords shared with Ajv. External references, cycles, arbitrary OpenAPI dialects, authentication, live traffic, performance and behavioral compatibility are outside scope. An example can demonstrate an incompatibility. Passing a finite set of examples cannot establish that every existing consumer will keep working. No HTTP service is started or contacted.
