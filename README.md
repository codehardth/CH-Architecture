# CH-Architecture

Can a team check Functional Core, Imperative Shell (FCIS) boundaries automatically while retaining evidence for human review? The first five experiments cover C# purity, dependency direction, union handling and build enforcement. The roadmap extends the work to TypeScript and service contracts.

**เริ่มที่ [POC-04](poc-04/README.md)** เพื่อทดลองตรวจสถาปัตยกรรมจาก YAML ไฟล์เดียว ส่วน POC-01 ถึง POC-03 เก็บชุดทดสอบและผลเปรียบเทียบแต่ละด้านไว้ให้รันซ้ำ

## Experiments

| Experiment | Question | SDK | Evidence |
|---|---|---|---|
| [POC-01 · Purity](poc-01/README.md) | Which operations do three Roslyn analyzers flag? | 10.0.100 | [72-case comparison](poc-01/results/matrix.csv) |
| [POC-02 · Dependencies](poc-02/README.md) | What changes when the model and implementation disagree? | 10.0.100 | [17 fixtures across four tools](poc-02/results/outcomes.md) |
| [POC-03 · C# 15 unions](poc-03/README.md) | Can the compiler and analyzers prevent missing cases and executable payloads? | 11.0.101 | [47 cases](poc-03/results/outcomes.md) |
| [POC-04 · Unified policy](poc-04/README.md) | Can a single specification catch violations and missing checks? | 11.0.101 | [32 scenarios](poc-04/results/outcomes.md) |
| [POC-05 · Interprocedural purity](poc-05/README.md) | Which Core entry points reach a prohibited operation across assemblies? | 11.0.101 | [33 entry points and 72 replay cases](poc-05/results/outcomes.md) |

Each experiment pins its own SDK. Enter the relevant directory before running commands. Keep the full checkout because POC-04 and POC-05 reuse the POC-03 analyzer, and POC-05 also reads fixtures from POC-01 and POC-04. POC-01 preserves the historical analyzer snapshot and measurements. Its three candidates all fell short of its strict benchmark thresholds.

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

POC-06 and POC-07 run in parallel. Planned capabilities below are separate from the gate currently available in POC-04.

| Stage | Experiment | Research question |
|---|---|---|
| POC-06 | Alias and escape analysis | Can Roslyn distinguish writes to fresh local objects from writes through aliases, shared state and nested inputs? |
| POC-07 | Comparative frontend architecture testing | On identical TypeScript fixtures, how do ArchUnitTS, ts-arch, dependency-cruiser and eslint-plugin-boundaries compare on detection, false alarms, configuration and YAML generation? |
| POC-08 | Frontend purity | Which effects can ESLint Functional and React purity rules detect, and where would a custom TypeScript analyzer help? |
| POC-09 | REST contracts | Can OpenAPI checks identify incompatible changes between providers and consumers? |
| POC-10 | gRPC contracts | Can Buf detect Protobuf breaks, and can Connect-ES and gRPC-Web clients use the declared RPC and streaming modes? |
| POC-11 | SSE and WebSocket contracts | Can AsyncAPI and JSON Schema checks validate event names, payloads and direction? |
| POC-12 | GraphQL contracts | Which schema changes invalidate actual queries, mutations or subscriptions? |
| POC-13 | Unified full-stack architecture gate | Can one specification drive backend, frontend and contract checks with consistent evidence and exit codes? |
| POC-14 | Real-world validation | What are the detection rates, false positives, coverage gaps and costs on existing repositories? |
| POC-15 | AI agent integration | Can Claude Code and Codex use the same policy and diagnostic paths during edits and review? |

[License](LICENSE)
