# POC-MQ07 · Observed results

[Experiment](../README.md) · [Observed histories and checkpoints](evidence.json)

Each sequence lists the versions committed for one order. The paused column shows the state
before releasing the held worker, supplying the missing version or starting the replacement.
Waiting lists versions stored at that checkpoint. Consumers counts the listeners observed on
the initial queue, updated after the join. Each restart used one replacement for the payment.

| Case | Consumers | Paused | Waiting | Final commits | Verdict | Reason |
|---|---:|---|---|---|---|---|
| serial-blind | 1 | — | — | 1 → 2 → 3 | Review | UnconditionalWrite |
| serial-checked | 1 | — | — | 1 → 2 → 3 | Review | NonAtomicCheck |
| serial-cas | 1 | — | — | 1 → 2 → 3 | Review | NoGapRecovery |
| serial-sequenced | 1 | — | — | 1 → 2 → 3 | Pass | Contiguous |
| two-consumers-clean | 2 | — | — | 1 → 2 → 3 | Review | ConcurrentUnconditionalWrite |
| reversed-blind | 1 | 1 → 3 | — | 1 → 3 → 2 | Block | OutOfOrder |
| reversed-cas | 1 | 1 | — | 1 → 2 | Block | MissingEffect |
| reversed-sequenced | 1 | 1 | 3 | 1 → 2 → 3 | Pass | Contiguous |
| parallel-blind | 2 | 1 → 3 | — | 1 → 3 → 2 | Block | OutOfOrder |
| parallel-sequenced | 2 | 1 | 3 | 1 → 2 → 3 | Pass | Contiguous |
| retry-blind | 2 | 1 → 3 | — | 1 → 3 → 2 | Block | OutOfOrder |
| retry-sequenced | 2 | 1 | 3 | 1 → 2 → 3 | Pass | Contiguous |
| read-write-race | 2 | 1 → 2 | — | 1 → 2 → 2 → 3 | Block | DuplicateEffect |
| cas-race | 2 | 1 → 2 | — | 1 → 2 → 3 | Pass | Contiguous |
| skip-gap-race | 2 | 1 → 2 | — | 1 → 2 → 3 | Review | NoGapRecovery |
| independent-orders | 2 | 1 | — | 1 → 2 → 3 | Pass | Contiguous |
| consumer-joins | 2 | 1 | 3 | 1 → 2 → 3 | Pass | Contiguous |
| missing-paid | 1 | 1 | 3 | 1 | Review | MissingPredecessor |
| changed-payment | 1 | — | — | 1 → 2 → 3 | Block | ConflictingPayload |
| restart-before-write | 1 | 1 | — | 1 → 2 → 3 | Pass | Contiguous |
| restart-staged | 1 | 1 | 2 | 1 → 2 → 3 | Pass | Contiguous |
| restart-blind | 1 | 1 → 2 | — | 1 → 2 → 2 → 3 | Block | DuplicateEffect |
| restart-sequenced | 1 | 1 → 2 | — | 1 → 2 → 3 | Pass | Contiguous |
| restart-mid-drain | 1 | 1 → 2 | 3 | 1 → 2 → 3 | Pass | Contiguous |
