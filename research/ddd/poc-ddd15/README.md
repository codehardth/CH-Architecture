# POC-DDD15 · Cross-aggregate transaction boundary

[SQLite trials](transactions.py) · [Evidence](../poc-ddd10/results/evidence.json) · [Run Phase 5](../poc-ddd10/README.md#run-phase-5)

The trial database assigns each connection an ID before tracing begins. The audit key combines the caller label, connection ID and sequence number of the SQLite BEGIN on that connection. Triggers record updates to Invoice and Customer in the same transaction, so rolled-back writes leave no audit rows. For each surviving transaction the query `<PartOfTransaction Mutates` finds the changed roots. A separate connection checks both the stop point and the final state. Each array contains invoice revision, invoice amount, customer credit used and pending work count, in that order.

| Policy and scenario | Observation |
|---|---|
| Single root | Only Invoice changes |
| Atomic update | Both roots share a commit |
| Rollback then retry | Both roots retain their original values at the stop point |
| Split update then retry | Invoice changes before Customer. Retry hides the partial state |
| Two commits on one connection | Final values agree with the allowed atomic case but there are two commit groups |
| Two connections reuse a label | Separate commit groups expose the split despite matching final values |
| Workflow, joint update | An atomic pair violates this fixture's separate-commit requirement |
| Workflow, worker recovery | Invoice and pending work commit together. A failed worker rolls back. Retry consumes the work and duplicate delivery leaves credit unchanged |
| Two guarded writers | The second update affects zero rows after the first advances the revision |
| Two unguarded writers | A stale update replaces the first writer's amount |

The final two tests use two connections with controlled interleaving. They demonstrate an optimistic concurrency check under one schedule. Transaction identifiers, the queue and the idempotency ledger are local to this fixture. The study does not prove distributed atomicity or test process termination.
