# POC-DDD06 · Aggregate root discovery

[Run the shared discovery CLI and tests](../poc-ddd01/README.md#run). The [reference lifecycle](lifecycle.json) is synthetic. The [decision function](Aggregates.cs) reads only materialized observations and emits review candidates.

| Fixture | Expected lifecycle | Result |
|---|---|---|
| Sales.Order | Independent save contract. AddLine checks units before creating a child. No domain base class. | Root candidate |
| Sales.Line | Own identity, created through Order and added to its private readonly list. | Child of Order |
| Billing.Invoice | Inherits Id, has a save contract and changes Paid under a guard. | Root candidate |
| Billing.Order | ID alone, no observed transition or persistence contract. | Uncertain |

All four results matched. Adding independent Line persistence yields a conflict. Removing the Order save contract leaves its status uncertain. The verifier also checks that the file and line evidence covers transitions, guarded methods, store declarations and calls.

The experiment uses a property named Id on the type or a base class. It looks for writes to the current instance or fresh children added to a private readonly list. A store contract plus a transition supports a root candidate. Direct assignments, increments and decrements on the current instance count as transitions. Object initializers on a new instance and nested function bodies supply no direct transition evidence for the enclosing method. The presence of a guard is evidence for review. It cannot establish that all paths preserve an invariant. The tool cannot resolve ORM lifecycle, shared aliases, factories, indirect collection writes or transactional consistency. It never approves entities for Pragmatic.

POC-14E and 14F remain open. Revisit identity and inherited storage with their results. Domain owners still need to confirm the creation, update, persistence and deletion boundaries on real code.
