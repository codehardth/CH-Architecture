# POC-DDD06 · Aggregate root discovery

[Run the shared discovery CLI and tests](../poc-ddd01/README.md#run). The [reference lifecycle](lifecycle.json) is synthetic. The [decision function](Aggregates.cs) reads only materialized observations and emits review candidates.

| Fixture | Expected lifecycle | Result |
|---|---|---|
| Sales.Order | Independent save contract. AddLine checks units before creating a child. No domain base class. | Root candidate |
| Sales.Line | Own identity, created through Order and added to its private readonly list. | Child of Order |
| Billing.Invoice | Inherits Id, has a save contract and changes Paid under a guard. | Root candidate |
| Billing.Order | ID alone, no observed transition or persistence contract. | Uncertain |

All four results matched. Adding independent Line persistence yields a conflict. Removing the Order save contract leaves its status uncertain. The verifier also checks that the file and line evidence covers transitions, guarded methods, store declarations and calls.

The experiment uses a property named Id on the type or a base class. It looks for writes to the current instance or fresh children added to a private readonly list. A store contract plus a transition supports a root candidate. `Save` on any interface is a store contract. `Add`, `AddAsync` and `SaveAsync` count only on an interface named `I…Repository`, with the type as the first parameter. That naming signal supports roots and child conflicts and does not vote on contexts. Direct assignments, increments and decrements on the current instance count as transitions. Object initializers on a new instance and nested function bodies supply no direct transition evidence for the enclosing method. The presence of a guard is evidence for review. It cannot establish that all paths preserve an invariant. The [Phase 2 graph](../poc-ddd06d/README.md) adds simple factories and reviewed cascade metadata. Shared references and runtime transaction behavior still need verification. It never approves entities for Pragmatic.

[POC-14E](../../fcis/poc-14e/README.md) and [14F](../../fcis/poc-14f/README.md) now compare discovery with a private replay. [DDD06A](../poc-ddd06a/README.md) adds marker evidence independently of this lifecycle view. Domain owners still need to confirm the creation, update, persistence and deletion boundaries on real code.
