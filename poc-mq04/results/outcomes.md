# POC-MQ04 · Observed results

[Experiment](../README.md) · [Committed rows](evidence.json)

All rows use a Wolverine durable inbox. A control must expose exactly the listed violation.
Effects count committed reservations. Calls include retries.

| # | Scenario | Guard | Publishes | Received | IDs | Calls | Effects | Receipts | Conflicts | Verdict |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---|
| 1 | same envelope | Inbox | 2 | 2 | 1 | 1 | 1 | 0 | 0 | Pass |
| 2 | new envelopes, inbox only | Inbox | 2 | 2 | 2 | 2 | 2 | 0 | 0 | Control · DuplicateEffect |
| 3 | new envelopes, same intent | WolverineKey | 2 | 2 | 2 | 1 | 1 | 0 | 0 | Pass |
| 4 | distinct tenant, consumer and operation | WolverineKey | 4 | 4 | 4 | 4 | 4 | 0 | 0 | Pass |
| 5 | same key, changed units | WolverineKey | 2 | 2 | 2 | 1 | 1 | 0 | 0 | Control · MissingConflict |
| 6 | new envelopes, same intent | Receipt | 2 | 2 | 2 | 2 | 1 | 1 | 0 | Pass |
| 7 | distinct tenant, consumer and operation | Receipt | 4 | 4 | 4 | 4 | 4 | 4 | 0 | Pass |
| 8 | same key, changed units | Receipt | 2 | 2 | 2 | 2 | 1 | 1 | 1 | Pass |
| 9 | second ID while first transaction is open | WolverineKey | 2 | 2 | 2 | 1 | 1 | 0 | 0 | Pass |
| 10 | two concurrent handlers | CheckThenInsert | 2 | 2 | 2 | 2 | 2 | 0 | 0 | Control · DuplicateEffect |
| 11 | two concurrent handlers | Receipt | 2 | 2 | 2 | 2 | 1 | 1 | 0 | Pass |
| 12 | retry before commit | Receipt | 1 | 1 | 1 | 2 | 1 | 1 | 0 | Pass |
| 13 | retry after commit | Inbox | 1 | 1 | 1 | 2 | 2 | 0 | 0 | Control · DuplicateEffect |
| 14 | retry after commit | WolverineKey | 1 | 1 | 1 | 2 | 2 | 0 | 0 | Control · DuplicateEffect |
| 15 | retry after commit | Receipt | 1 | 1 | 1 | 2 | 1 | 1 | 0 | Pass |
| 16 | new envelopes, same intent | SqlTransaction | 2 | 2 | 2 | 1 | 1 | 0 | 0 | Pass |
| 17 | distinct tenant, consumer and operation | SqlTransaction | 4 | 4 | 4 | 4 | 4 | 0 | 0 | Pass |
| 18 | same key, changed units | SqlTransaction | 2 | 2 | 2 | 1 | 1 | 0 | 0 | Control · MissingConflict |
| 19 | second ID while first transaction is open | SqlTransaction | 2 | 2 | 2 | 1 | 1 | 0 | 0 | Pass |
| 20 | retry before commit | SqlTransaction | 1 | 1 | 1 | 2 | 1 | 0 | 0 | Pass |
