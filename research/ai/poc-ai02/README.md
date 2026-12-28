# POC-AI02 · Cross-layer semantic consistency

**ผลที่แสดงถูกทุกตัวอย่างยังซ่อนกฎธุรกิจที่เขียนซ้ำได้** เมื่อ UI คำนวณเกณฑ์เอง ผลปกติตรงกับ Domain ทั้ง 10 ตัวอย่าง เราจึงคงยอดเงินเดิมแล้วกลับค่า requiresReview เฉพาะในข้อมูลทดสอบ ปรากฏว่า UI ที่คำนวณซ้ำไม่รับการเปลี่ยนแปลงทั้ง 10 ครั้ง

[Contract](architecture.yaml) · [Proposed decision](ADR-AI02-001.md) · [Measured cases](results/evidence.json)

## What is compared

The fixture represents a quote in non-null integer USD cents. Core alone decides whether review is required. The policy threshold is an independent test oracle. The implementation contains the actual rule. No production thresholds are changed.

| Layer | Executed check |
|---|---|
| [SQLite](schema.sql) | Create a strict table in memory, inspect nullability and type, round-trip valid integers and attempt null, negative, fractional and excessive values |
| [.NET 11](Domain.cs) | Compile the C# source, inspect the amount type and unit, call Orders.Decide and serialize the result with System.Text.Json |
| [OpenAPI 3.1](openapi.yaml) | Validate the inline GET /quote 200 response schema with JSON Schema 2020-12, check required fields, unit and bounds, and validate actual serialized rows |
| [TypeScript](view.ts) | Resolve the Quote interface with the TypeScript compiler, inspect the review expression and execute the renderer on the rows and inverted flags |

The ten amounts include the 99/100-cent transition, both sides of the review threshold and the largest two allowed integers. On a successful storage check the returned integers feed the domain. When a storage probe fails, the original values drive subsequent diagnostics and the storage violation is retained.

## Results

34 scenarios matched, including 2 passes, 25 blocks, 1 review and 6 expected check failures. Six additional tests cover the specification, SQL, CLI, timeout and boundary values.

- The reference UI displays 9,007,199,254,740,990 cents as $90,071,992,547,409.90. Dividing by 100 and applying toFixed(2) gave $90,071,992,547,409.91. The amount was a safe integer before conversion.
- A UI that duplicates the threshold and one that rewrites the parameter both match every ordinary output. Both ignore the ten inverted flags. A direct alias that preserves the flag but exceeds the simple syntax profile is routed to human review.
- Changing the C# comparison from greater-than to greater-than-or-equal changes the decision exactly at 100,000 cents.

## Reproduce on Linux

Use Python 3.12 with SQLite 3.37 or later, .NET SDK 11.0.101 and Node 24. The TypeScript compiler is locked in POC-08. Run on a trusted checkout or an isolated worker without credentials. The experiment compiles and executes the C# and TypeScript fixtures.

```sh
npm ci --ignore-scripts --prefix research/fcis/poc-08
cd research/ai/poc-ai02
python3 -m pip install -r requirements.txt
python3 gate.py
python3 -m unittest -v
python3 benchmark.py
```

The CLI also accepts `--root` with a directory containing architecture.yaml, schema.sql, Domain.cs, openapi.yaml and view.ts. The checked-in harness supplies the fixed project, entry point and compiler probe. JSON on stdout identifies layer, rule, reason and the decision record. Exit codes are 0 pass, 1 block, 2 check-failed and 3 review. Failures take priority over blocks and reviews. The benchmark caches equivalent compiled inputs within one process and checks the committed snapshot. Use `--write` only for deliberate evidence updates.

## Limits

This is a bounded contract experiment. It exercises SQLite and a single inline response schema. There is no HTTP server, production data or generic ORM mapping discovery. SQL column names, the unit attribute, the JSON extension and the TypeScript alias identify units by convention. Metadata and a finite set of probes cannot establish universal semantic equivalence. The checker conservatively reviews indirect rendering expressions. It assumes a trusted specification. A coordinated change to the policy and every implementation needs independent policy review.
