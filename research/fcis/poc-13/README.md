# POC-13 · Unified full-stack architecture gate

สั่งตรวจทั้งเจ็ดด้านด้วย [architecture.yaml](architecture.yaml) ไฟล์เดียว แต่ละด้านระบุแหล่งข้อมูลและใช้กฎของตัวตรวจเดิม เมื่อมีหลายปัญหาพร้อมกันรายงานยังเก็บทุกผลไว้แม้บางตัวตรวจทำงานไม่สำเร็จ

[Evidence](results/evidence.json) · [Adapter code](gate.py) · [Experiments](benchmark.py)

## What runs

| Required check | Input | Live evidence |
|---|---|---|
| Backend | POC-04 demo and policy | .NET build, references, compiler diagnostics, per-layer analyzer coverage including FC012 on Core |
| Frontend | price.ts and POC-08 policy | TypeScript compiler and call trace from the exported function. Other exports and load-time code need review |
| Database | repository.ts and POC-DB01 layer | Resolved TypeScript driver imports and operations, with pg allowed in Infrastructure |
| REST | orders.yaml and response.json | POC-09 baseline, oasdiff, generated TypeScript client check and directional payload validation |
| gRPC | orders.proto against POC-10 baseline | Buf WIRE_JSON and FILE diagnostics, service presence and browser-incompatible client streams |
| SSE | feed.sse | POC-11 AsyncAPI operation, server direction, event name and payload |
| WebSocket | subscribe.json | POC-11 text envelope, channel, direction and payload |

The main command runs all seven checks each time. Each row records check name, inputs, status and engine evidence. The manifest digest covers the entry YAML alone. File paths are repository relative. Duplicate keys, missing slots, unknown settings, missing inputs, invalid scanner exits and timeouts cannot produce a passing run. No shell commands are accepted in YAML.

| Precedence, highest first | Exit | Meaning |
|---|---:|---|
| check-failed | 2 | At least one required result could not be established |
| block | 1 | A rule violation was observed |
| review | 3 | An unresolved call or capture needs review |
| pass | 0 | All required checks passed |

## Reproduce

Use a full trusted Linux x86-64 checkout with .NET SDK 11.0.101, Node 24 and Python 3.12. MSBuild evaluates project targets. Run these commands at the repository root.

```sh
python3 -m pip install -r research/fcis/poc-04/requirements.txt
for dir in research/fcis/poc-08 research/fcis/poc-09 research/fcis/poc-10 research/fcis/poc-11; do
  (cd "$dir" && npm ci --ignore-scripts) || exit 1
done
cd research/fcis/poc-13
python3 gate.py architecture.yaml
python3 -m unittest -v
node --test scope.test.mjs
python3 benchmark.py
```

To check a proposed change, copy the manifest and change the input path for that slot to a file in the checkout. Keep a separate baseline. The gate emits JSON on stdout and returns the decision code. The benchmark returns zero when all expected decisions match the recorded evidence. Use `python3 benchmark.py --write` only for intentional snapshot updates.

## Results and limits

26 scenarios matched, with 4 passes, 12 blocks, 6 reviews and 4 expected check failures. Six additional tests cover orchestration and failure handling, and one covers which TypeScript exports and load-time statements need review. The benchmark first executes the complete baseline. It then reruns each changed adapter on mutated inputs, reusing the other baseline results. Two mixed cases combine those observations to test precedence. The CLI itself does no cross-run caching.

- A clock read inside Core and one inside a TypeScript helper both block. The database adapter detects moving the same PostgreSQL code from Infrastructure into Core.
- The frontend checker follows one exported function. [scope.mjs](scope.mjs) reports every other runtime export of that file, and load-time code in it and its local imports, as review. Plain constant values and types pass. A file without exactly one exported function fails the check.
- A proto that imports another file, such as Timestamp, is compared by its own services. The descriptor set lists imports first.
- Changing readOrder breaks the sample consumer's indexed operation type. Renaming placeOrder still passes because the consumer uses the path for that operation. A negative response amount blocks with unchanged schema.
- Stream direction comes from the observer. A truncated SSE event needs review. Missing captures fail the check.
- This composition checks the selected fixtures. It does not establish semantic agreement across all layers or discover unlisted entry points. The database check uses the TypeScript profile. The gRPC check uses Buf descriptors and omits the generated-client and transport exercises from POC-10. GraphQL remains deferred.
- The gate uses the referenced policies in the checkout. Detecting a coordinated change to those policies and implementation is future POC-AI01 work. Existing main-branch enforcement is unchanged.
