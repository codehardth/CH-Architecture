# POC-14P · Transaction and persistence boundaries

[Transaction](transaction.py) · [Snapshots](../poc-14k/results/evidence.json) · [Run](../poc-14k/README.md#run-all-six-experiments)

Each trial uses a fresh SQLite database on disk. A transaction deletes one line, inserts its replacement and records an outbox event. A separate connection observes the committed rows after the fault, after retry and after duplicate execution. An unchanged second line guards against an overbroad delete. Reusing a command ID with a different payload must fail without changing either table.

| Injected failure | Before retry | Verdict |
|---|---|---|
| After delete, before insert | Both original lines, no event | Pass |
| After insert | Both original lines, no event | Pass |
| After outbox write | Both original lines, no event | Pass |
| Confirmation lost after commit | Replacement and one event | Pass |
| Separate commit after delete | Missing line | Block |
| Separate commit after insert | Replacement without event | Block |

All six recoveries ended with the expected rows and exactly one event. A later retry cannot erase a partial commit. The verifier checks the before and after counts against [MQ03](../../messaging/poc-mq03/README.md) for the outbox and committed cases. For the order-only failure it checks the verdict and the persisted order and outbox counts at the stop point. The [DB06 roadmap](../../../ROADMAP.md#database-track) also calls for concurrency and multiple stores. This study covers one local producer transaction and an independent replay consumer. Distributed atomicity, concurrency and real process termination remain outside this test.
