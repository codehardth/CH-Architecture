# POC-DDD08 · Entity identity and lifecycle

[Lifecycle](Invoice.cs) · [Repository](../../fcis/poc-14g/store.py) · [Run Phase 4](../../fcis/poc-14g/README.md#run-phase-4) · [Trace](../../fcis/poc-14g/results/evidence.json)

Both the API and import paths create invoice 41, reload it through SQLite, edit the draft, issue it and close it. Each command receives a newly deserialized row. Four successful writes preserve ID 41 and advance the revision from 1 to 4. Each write has exactly one matching outbox row. A different object instance with the same stored identity is allowed.

The 13-step trace also exercises a missing row, invalid ID, duplicate creation, replacement with ID 42, premature close, invalid amount, interrupted edit, prior-period edit and closed invoice edit. Five additional corrupt reload inputs vary the ID, amount, period, revision and stage. Checks compare the entire committed invoice and event history after every step. The snapshot shows the common trace only after both routes and hosts agree.

Separate boundary checks advance a draft from revision 2,147,483,646 to 2,147,483,647. At that limit, an otherwise valid edit, issue or close returns `revision` before any write. Both routes must leave the last invoice and its outbox history intact.

An injected exception after writing the invoice and before enqueueing the event produces load and save calls. A new connection still sees revision 1 and the original event. Retrying the same key produces revision 2 and one additional event. This demonstrates local rollback with a single writer. It does not establish distributed atomicity or concurrent update safety.
