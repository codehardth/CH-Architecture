# CH-Architecture

Can a team check Functional Core, Imperative Shell (FCIS) boundaries automatically while retaining evidence for human review? These experiments cover C# and TypeScript purity, dependency direction, union handling and build enforcement. The experiments also test REST compatibility and database access rules.

**เริ่มที่ [POC-04](poc-04/README.md)** เพื่อทดลองตรวจสถาปัตยกรรมจาก YAML ไฟล์เดียว ส่วน POC-01 ถึง POC-03 เก็บชุดทดสอบและผลเปรียบเทียบแต่ละด้านไว้ให้รันซ้ำ

## Experiments

| Experiment | Question | SDK | Evidence |
|---|---|---|---|
| [POC-01 · Purity](poc-01/README.md) | Which operations do three Roslyn analyzers flag? | 10.0.100 | [72-case comparison](poc-01/results/matrix.csv) |
| [POC-02 · Dependencies](poc-02/README.md) | What changes when the model and implementation disagree? | 10.0.100 | [17 fixtures across four tools](poc-02/results/outcomes.md) |
| [POC-03 · C# 15 unions](poc-03/README.md) | Can the compiler and analyzers prevent missing cases and executable payloads? | 11.0.101 | [47 cases](poc-03/results/outcomes.md) |
| [POC-04 · Unified policy](poc-04/README.md) | Can a single specification catch violations and missing checks? | 11.0.101 | [32 scenarios](poc-04/results/outcomes.md) |
| [POC-05 · Interprocedural purity](poc-05/README.md) | Which Core entry points reach a prohibited operation across assemblies? | 11.0.101 | [33 entry points and 72 replay cases](poc-05/results/outcomes.md) |
| [POC-06 · Alias and escape analysis](poc-06/README.md) | Can the same helper mutate a fresh object and a borrowed one safely? | 11.0.101 | [48 probes](poc-06/results/outcomes.md) |
| [POC-07 · Frontend architecture](poc-07/README.md) | Which TypeScript dependencies do four tools detect under one policy? | Node 24 | [32 importers](poc-07/results/outcomes.md) |
| [POC-08 · Frontend purity](poc-08/README.md) | Can we trace hidden effects through helpers and distinguish database calls from data? | Node 24 | [65 probes](poc-08/results/outcomes.md) |
| [POC-09 · REST contracts](poc-09/README.md) | Which OpenAPI changes break existing clients and examples? | Node 24 | [30 scenarios](poc-09/results/outcomes.md) |
| [POC-DB01 · Database access](poc-db01/README.md) | Can Core and Shell avoid direct database dependencies? | 11.0.101 + Node 24 | [48 probes](poc-db01/results/outcomes.md) |

Use the toolchain specified in each experiment. Enter the relevant directory before running commands. Keep the full checkout because POC-04 and POC-05 reuse the POC-03 analyzer, and POC-05 also reads fixtures from POC-01 and POC-04. POC-01 preserves the historical analyzer snapshot and measurements. Its three candidates all fell short of its strict benchmark thresholds.

## Try the gate

Use a trusted Linux checkout with Python 3.12 and .NET SDK 11.0.101. MSBuild can run custom project targets.

```bash
cd poc-04
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 gate.py --json
```

The coordinator distinguishes pass (0), block (1), incomplete check (2) and human review (3). Read the [policy](poc-04/architecture.yaml) and [scope limits](poc-04/README.md#limits) before using the results. A clean scan cannot prove that every path is pure.

## Roadmap

POC-10 and POC-SQ01 run in parallel. The contract, database and SonarQube tracks will inform POC-13. The planned checks below are separate from the current POC-04 gate.

| Stage | Experiment | Research question |
|---|---|---|
| POC-10 | gRPC contracts | Can Buf detect Protobuf breaks, and can Connect-ES and gRPC-Web clients use the declared RPC and streaming modes? |
| POC-11 | SSE and WebSocket contracts | Can AsyncAPI and JSON Schema checks validate event names, payloads and direction? |
| POC-12 | GraphQL contracts | Which schema changes invalidate actual queries, mutations or subscriptions? |
| POC-13 | Unified full-stack architecture gate | Can one specification drive backend, frontend and contract checks with consistent evidence and exit codes? |
| POC-14 | Real-world validation | What are the detection rates, false positives, coverage gaps and costs on existing repositories? |
| POC-15 | AI agent integration | Can Claude Code and Codex use the same policy and diagnostic paths during edits and review? |

### Database track

[POC-08](poc-08/database.md) established the driver-call baseline. A read can depend on mutable state just as a write can change it. Access rules, schema compatibility and operational guarantees need different evidence.

| Stage | Experiment | Research question |
|---|---|---|
| POC-DB02 | RDBMS schema and migration compatibility | Can PostgreSQL and other relational migrations preserve constraints and support old and new readers and writers? |
| POC-DB03 | NoSQL document and schema validation | Do MongoDB collection validators, stored documents and writers agree across versions? |
| POC-DB04 | Cache, Redis and key ownership | Do key prefixes, ACLs, encodings and expiry policies match the owning service? |
| POC-DB05 | Cross-bounded-context data ownership | Do effective roles and query paths preserve declared ownership of tables and collections? |
| POC-DB06 | Transaction boundaries and data consistency | Which guarantees survive failures, retries and concurrent updates across stores? |

### SonarQube Community Build track

Keep CH verdicts available locally and on pull requests. Compare native detection first. Importing CH findings into the baseline would hide gaps and double-count detections. Use a separate project for the combined run.

| Stage | Experiment | Research question |
|---|---|---|
| POC-SQ01 | Native comparison | On shared fixtures, which architecture violations do Community Build and CH detect independently? Separate unrelated findings, unsupported inputs, reviews and failed checks from false positives and misses. |
| POC-SQ02 | Generic Issue Report exporter | Can we preserve rule IDs, locations and evidence in [external issues](https://docs.sonarsource.com/sonarqube-community-build/analyzing-source-code/importing-external-issues/generic-issue-import-format) while keeping policy in CH? |
| POC-SQ03 | Quality Gate and CI | How do imported issues affect the main-branch gate? Test pull request enforcement independently, including review, scanner failure and timeout. |
| POC-SQ04 | Combined analysis | What extra coverage remains after matching native and imported findings by cause and location? Retain both sources for audit. |

[License](LICENSE)
