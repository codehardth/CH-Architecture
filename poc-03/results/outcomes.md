# POC-03 results

All 47 cases matched their expected diagnostic IDs and severities.

[Protocol](../README.md) · [Test inputs](../cases.yaml) · [Diagnostics](evidence.json)

| Policy | Pass | Review | Block |
|---|---:|---:|---:|
| Default policy | 10 | 1 | 30 |
| One policy change | 4 | 0 | 2 |

Compiler warnings are shown at native severity. The demo promotes warnings to errors. A blocked negative fixture is an expected test outcome.

| Case | C# 15 | CH unions | Core purity | Decision |
|---|---|---|---|---|
| all-three | — | — | — | pass |
| combined-pattern | — | — | — | pass |
| guarded-with-backup | — | — | — | pass |
| new-case-missing | CS8509 | DU001 | — | block |
| guarded-only | CS8846 | DU001 | — | block |
| discard-hides-review | — | DU001, DU002 | — | block |
| var-catch-all | — | DU001, DU002 | — | block |
| empty-property-pattern | — | DU001, DU002 | — | block |
| explicit-statement | — | — | — | pass |
| partial-statement | — | DU001 | — | block |
| default-statement | — | DU001, DU002 | — | block |
| normal-int-switch | — | — | — | pass |
| namespace-alias | — | DU003 | — | block |
| storage-assembly | — | DU003 | — | block |
| prefix-lookalike | — | — | — | pass |
| init-property | — | — | — | pass |
| mutable-setter | — | DU004 | — | block |
| mutable-field | — | DU004 | — | block |
| init-array | — | DU004 | — | block |
| list-property | — | DU004 | FC012U | block |
| nested-state | — | DU004 | — | block |
| nested-immutable | — | — | — | pass |
| recursive-record | — | — | — | pass |
| executable-delegate | — | DU005 | — | block |
| hidden-capability | — | DU005 | — | block |
| deferred-payload | — | DU005 | — | block |
| computed-member | — | DU005 | — | block |
| method-in-effect | — | DU005 | — | block |
| wrong-return | — | DU005 | — | block |
| task-return | — | DU005 | FC012U | block |
| missing-entry | — | DU000 | — | block |
| ambient-time | — | — | FC012 | block |
| mutate-input | — | — | FC012 | block |
| hidden-io | — | — | FC012 | block |
| shell-io | — | — | — | pass |
| effect-with-io | — | DU005 | FC012 | block |
| fully-covered-with-default | — | DU002 | — | block |
| opaque-callback | — | — | FC012U | review |
| union-in-list | — | DU003, DU004 | — | block |
| hidden-clock-in-property | — | DU005 | FC012 | block |
| mutable-base | — | DU004, DU005 | — | block |
| relax-coverage | — | — | — | pass |
| relax-discard | — | DU001 | — | block |
| relax-boundary | — | — | — | pass |
| relax-mutation | — | — | — | pass |
| relax-effect | — | — | — | pass |
| misbound-assembly | — | DU000 | — | block |

## Build checks

- Clean demo passed with `orders=5 attempts=10 writes=5`.
- Modified Demo/Shell (missing-arm) failed with CS8509, DU001.
- Modified Demo/Shell (discard) failed with DU001, DU002.
- Modified Demo/Core (invalid-effect) failed with DU003, DU004, DU005, FC012.
- Rejected 5 invalid policy inputs before analysis.
