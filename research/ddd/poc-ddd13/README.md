# POC-DDD13 · Domain invariant enforcement

[Rules](Rules.cs) · [Entrypoints](../../fcis/poc-14q/Handler.cs) · [Run Phase 4](../../fcis/poc-14g/README.md#run-phase-4) · [Evidence](../../fcis/poc-14g/results/evidence.json)

The synthetic Billing aggregate owns the amount rule. It accepts integer minor units from 1 through 100,000 inclusive. Only drafts in the current Bangkok billing month can be edited. Closing is final. The fixture provisionally rejects editing a March draft in April and leaves the existing March edit intact. **Domain-owner approval is pending** for the amount range, lifecycle and rollover policy. No customer policy is inferred.

The independent oracle submits -1, 0, 1, 50, 100,000 and 100,001 on each route, in both host zones. The API and batch import accept three and reject three each. Every rejection makes only a load call and preserves both tables. A deliberately unsafe writer skips the aggregate and commits all three invalid amounts. The verifier requires these bypasses to be visible in the database. The [lifecycle replay](../poc-ddd08/README.md) also checks rejected updates against nonempty state.

Creation and reload use the same six-digit `YYYYMM` range with months 01 through 12. On both routes, January 0999 must leave the invoice and outbox tables empty. January 1000 must commit period 100001 and one event.

This tests application enforcement with no database amount constraint. A database constraint or additional entry points would need their own controls.
