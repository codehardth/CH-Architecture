# POC-MQ10 · Recovery results

[Experiment](../README.md) · [Measurements](evidence.json) · [Expected outcomes](../Checks.cs)

Verified 21 cases. Pass 5, Block 16.
All verdicts, findings, checkpoint counts and eight policy controls matched expectations.

## Work in transit

| Checkpoint | Observed |
|---|---:|
| Handlers parked before the process was killed | 21 |
| Consumer ACKs before the kill | 14 |
| PostgreSQL inbox rows still Incoming | 7 |
| Returned to RabbitMQ after the kill | 7 |
| Follow-ups pending in the outbox during the outage | 21 |
| Ready after the broker restart, before publishing follow-ups | 7 |
| Ready after publisher confirms, before worker restart | 28 |
| Follow-ups with one committed effect after worker restart | 21 |
| Redeliveries counted by RabbitMQ after broker restart | 7 |
| Ready or unacknowledged after the last replay | 0 |

## Original reservation

Counts are cumulative committed reservations per order. Each reservation is two units. The separate follow-up reserves three units on a different order. A manual replay cannot erase a failed restart.

| # | Listener | Killed at | Guard | Custody | At kill | Restart | Same ID | New ID | Verdict | Findings |
|---|---|---|---|---|---:|---:|---:|---:|---|---|
| 1 | Inline | BeforeCommit | None | Broker | 0 | 1 | 2 | 3 | Block | DuplicateOnReplay, DuplicateOnReissue |
| 2 | Inline | BeforeCommit | Envelope | Broker | 0 | 1 | 1 | 2 | Block | DuplicateOnReissue |
| 3 | Inline | BeforeCommit | Operation | Broker | 0 | 1 | 1 | 1 | Pass | — |
| 4 | Inline | AfterCommit | None | Broker | 1 | 2 | 3 | 4 | Block | DuplicateOnRestart, DuplicateOnReplay, DuplicateOnReissue |
| 5 | Inline | AfterCommit | Envelope | Broker | 1 | 1 | 1 | 2 | Block | DuplicateOnReissue |
| 6 | Inline | AfterCommit | Operation | Broker | 1 | 1 | 1 | 1 | Pass | — |
| 7 | Inline | ClaimOnly | Operation | Broker | 0 | 0 | 0 | 0 | Block | ClaimWithoutEffect, MissingOnRestart |
| 8 | Durable | BeforeCommit | None | Inbox | 0 | 1 | 1 | 2 | Block | DuplicateOnReissue |
| 9 | Durable | BeforeCommit | Envelope | Inbox | 0 | 1 | 1 | 2 | Block | DuplicateOnReissue |
| 10 | Durable | BeforeCommit | Operation | Inbox | 0 | 1 | 1 | 1 | Pass | — |
| 11 | Durable | AfterCommit | None | Inbox | 1 | 2 | 2 | 3 | Block | DuplicateOnRestart, DuplicateOnReissue |
| 12 | Durable | AfterCommit | Envelope | Inbox | 1 | 1 | 1 | 2 | Block | DuplicateOnReissue |
| 13 | Durable | AfterCommit | Operation | Inbox | 1 | 1 | 1 | 1 | Pass | — |
| 14 | Durable | ClaimOnly | Operation | Inbox | 0 | 0 | 0 | 0 | Block | ClaimWithoutEffect, MissingOnRestart |
| 15 | Buffered | BeforeCommit | None | None | 0 | 0 | 1 | 2 | Block | NoRecoverableCopy, MissingOnRestart, DuplicateOnReissue |
| 16 | Buffered | BeforeCommit | Envelope | None | 0 | 0 | 1 | 2 | Block | NoRecoverableCopy, MissingOnRestart, DuplicateOnReissue |
| 17 | Buffered | BeforeCommit | Operation | None | 0 | 0 | 1 | 1 | Block | NoRecoverableCopy, MissingOnRestart |
| 18 | Buffered | AfterCommit | None | Committed | 1 | 1 | 2 | 3 | Block | DuplicateOnReplay, DuplicateOnReissue |
| 19 | Buffered | AfterCommit | Envelope | Committed | 1 | 1 | 1 | 2 | Block | DuplicateOnReissue |
| 20 | Buffered | AfterCommit | Operation | Committed | 1 | 1 | 1 | 1 | Pass | — |
| 21 | Buffered | ClaimOnly | Operation | None | 0 | 0 | 0 | 0 | Block | NoRecoverableCopy, ClaimWithoutEffect, MissingOnRestart |
