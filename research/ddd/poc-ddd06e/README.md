# POC-DDD06E · Declaration and behavior conflicts

[Decision rules](Boundaries.cs) · [Ownership](../poc-ddd06d/README.md) · [Boundary checks](../poc-ddd07/README.md) · [Controls](../poc-ddd01/phase2.py)

Read `rootReviews` alongside `ownership`. Each row keeps the primary status, incoming role, lifecycle and marker evidence, and incoming collection observations separately. The top-level `markers` array retains missing and ambiguous configurations. A role of `NoObservedOwner` leaves independence unproven.

The status order is Conflict, Declared, Candidate, Inferred and Uncertain. The existing [entity ranking](../../fcis/poc-14e/Entities.cs) combines lifecycle observations and markers. A child with an independent repository contract or save, or a child that also carries a root marker, goes to the domain owner. DDD07 returns Review for the affected boundaries, even when the supplied model includes the edge.

A direct instance call to `Save(Line)` on a concrete repository is also evidence for review. The method name and bound first parameter are a convention. They do not establish a database write. Only a bound interface call can support a positive root cascade, and a constant null argument supplies no save evidence.

The fixture starts with Order and Invoice as convention candidates. Configuring the interface changes both to Declared while preserving lifecycle evidence. Adding an owning Cart changes Order to Conflict. Separately, marking Line as a root or adding its own Save contract creates a conflict. The independent Invoice stays Declared. Adding a second potential owner of Line leaves both edges unresolved. The verifier checks each case by recompiling changed source in a temporary directory.
