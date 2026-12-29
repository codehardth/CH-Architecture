# POC-DDD06D · Aggregate ownership graph

[Roslyn reader](Collections.cs) · [Decision rules](../poc-ddd06e/Boundaries.cs) · [Tests](../poc-ddd01/phase2.py) · [Run the fixture](../poc-ddd07/README.md)

The research CLI emits one `ownership` entry per supported private readonly List field. Its key includes the owner assembly and type, field and child assembly and type. Each observation includes the physical file, line and column. The role describes a proposed relationship. Only a separate reviewed model can activate a boundary check.

| Observed evidence | Result |
|---|---|
| A fresh list and a fresh child inserted into the current instance's field | Child candidate with allocation and insertion locations |
| A static factory whose single return creates the child, followed by a single-use local and Add | Include the allocation, factory call and Add sites |
| Factory call without insertion, shared type, cached result, uncertain insertion or replaced field | Unresolved |
| Save contract alone, a root save alone or a mapping alone | Unknown persistence |
| Bound interface Save call with reviewed cascade mapping for the exact field and child | Cascade path with both sites |
| Independent child Save contract or a direct instance Save call for the child | Unknown persistence and a conflict for an owned child |

The reader reuses [14J](../../fcis/poc-14j/README.md) for the concrete BCL list, constructor, mutator and local-origin checks. It distinguishes a live list, its read-only wrapper, a detached array and the mutable elements shared with that array. The ownership relation feeds the earlier lifecycle and entity rules. Uncertain edges remain visible in the graph.

A constructor can replace a readonly list. A deconstruction target or a by-reference use of that field invalidates its allocation evidence. Replacing a slot through deconstruction or inserting a borrowed element through an interface alias also leaves ownership unresolved. Unknown ownership prevents both cascade inference and boundary enforcement for that edge.

## Mapping evidence

The optional [review file](../poc-ddd07/reviewed.json) pins the relative path and lowercase SHA-256 of an inspected `*.hbm.xml` file. Without a review, XML contributes no evidence. The reader checks an explicit assembly, fully qualified class, field-access bag, one-to-many child and a cascade value of `all`, `all-delete-orphan` or `save-update`. The fixture models that subset of mapping metadata. A changed pin fails the scan. An unrelated field or disabled cascade supplies no path. This checks static evidence only. It never connects to a database, runs a mapping or proves that a transaction committed.

Coverage is limited to concrete, non-generic source classes, private readonly BCL Lists initialized at declaration and simple source factories. Unsupported storage shapes are outside the graph. Multiple lists of the same element type remain unresolved even when separate instances may exist. Helpers with branching returns, arbitrary data flow and undeclared ORM behavior need review.
