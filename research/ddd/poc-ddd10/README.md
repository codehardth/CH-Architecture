# POC-DDD10 · Repository boundary

[Repository adapters](repository.py) · [Graph bridge](study.py) · [Checks](verify.py) · [Synthetic evidence](results/evidence.json) · [CI](../../../.github/workflows/poc-domain-behavior.yml)

Can a generic store bypass a root-only write rule? The same edited invoice from [DDD08](../poc-ddd08/README.md) is supplied to a root adapter and two child adapters. A separate connection reads committed data after each run. A second invoice line guards against a broad update.

| Route | Invoice revision | First line | Conclusion |
|---|---:|---:|---|
| Root adapter | 2 | 60 | Allowed cascade through the invoice |
| Read-only projection | 1 | 50 | No write |
| Projection inserts invoice 99 | 1 | 50 | Unexpected write to invoices |
| Projection deletes line 2 | 1 | 50 | Unexpected write to lines |
| Direct child save | 1 | 60 | Confirmed bypass of the fixture rule |
| Generic store with child target | 1 | 60 | Same bypass |
| Rolled back child save | 1 | 50 | Attempted bypass, no committed change |
| Unconfirmed relationship | 1 | 60 | Review ownership |

The SQLite authorizer observes access to tables while statements are prepared. The graph combines the selected adapter and save target with observed reads, inserts, updates and deletes. The query `Calls Persists <Owns` checks the saved object for an owner. `Calls Writes` identifies the affected tables. An independent connection reads every invoice and line before and after the operation. A projection fails if the authorizer observes a write or the committed rows change. The fixture explicitly supplies the ownership assumption. A discovered relationship alone cannot activate the rule.

## Run Phase 5

From this directory on Linux with Python 3.12, SQLite and .NET SDK 10.0.1xx, run

```sh
dotnet build ../../graph/poc-graph01 -c Release -m:1
dotnet build ../../fcis/poc-14k -c Release -m:1
dotnet build -c Release -m:1
python3 -B verify.py
```

Rebuild when sources change. The verifier builds a temporary service fixture and runs the existing Roslyn probe. It compares the outcomes with independent expectations and the checked-in evidence. Use `--write` only for an intentional update. The study runs offline after SDK setup and restore. It sends no messages to an external broker.

To keep the facts, snapshot, queries and full witnesses, use a new output directory. Replay the saved queries without repeating the database scenarios.

```sh
python3 -B verify.py --export .work/example
dotnet ../../graph/poc-graph01/bin/Release/net10.0/Graph.dll query \
    .work/example/snapshot.json .work/example/queries.json > .work/replayed.json
```

## What the five experiments share

The C# [Core](Core/Phase5.Core.csproj) compiles the original Billing lifecycle and invariant source with CH.Purity and adds the issue decision. The executable exercises real handlers and runs MQ06 policy. Python controls the SQLite tests and compares their observations with the graph. Each case has a separate scope to prevent accidental links across experiments, especially between distinct delegate bindings.

| POC | Cases | Graph evidence | Independent evidence |
|---|---:|---|---|
| DDD10 | 8 | Save target, ownership and table access | All invoice and line rows before and after execution |
| [DDD11](../poc-ddd11/README.md) | 8 | Calls and callback effects | 14L probe verdict and source sites |
| [DDD12](../poc-ddd12/README.md) | 14 | Raised event, handler and publication | Event order, outbox, payments and MQ06 findings |
| [DDD14](../poc-ddd14/README.md) | 8 | Observed reads of a domain decision | 56 pairs of ordinary and inverted inputs |
| [DDD15](../poc-ddd15/README.md) | 10 | Root changes grouped by transaction | SQLite audit rows and recovery checkpoints |

[GRAPH01](../../graph/poc-graph01/README.md) supplies the typed model. [GRAPH03](../../graph/poc-graph03/README.md) normalizes, reloads and repacks the snapshot. [GRAPH02](../../graph/poc-graph02/README.md) runs 115 queries against 203 nodes and 169 edges. All five assessments consume reloaded graph matches. Incomplete, mismatched or truncated results fail verification. Runtime edge locations point to the observation code. Service call locations point to the analyzed C# source.

The complete flag describes the synthetic observations only. Rules, roles and transaction policies are fixture assumptions. Production enforcement and real DDD accuracy require domain-owner labels and independent evaluation.
