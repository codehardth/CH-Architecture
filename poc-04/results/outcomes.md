# POC-04 results

All 32 scenarios matched their expected decision and diagnostic IDs. 6 pairs changed only the specification.

[Method](../README.md) · [Policy](../architecture.yaml) · [Fixture definitions](../cases.yaml) · [Evidence](evidence.json)

| Pass | Block | Check failed | Review |
|---:|---:|---:|---:|
| 4 | 18 | 9 | 1 |

Build refers to the application build. Skipped means the gate stopped before compilation. A check failure indicates missing or unreliable evidence, including deliberate faults.

| Scenario | Build | Gate | Diagnostic IDs |
|---|---|---|---|
| clean | success | pass | — |
| forbidden-unused | success | block | AR004 |
| forbidden-type | failed | block | AR001, AR004 |
| cycle | skipped | block | AR002 |
| orphan | skipped | block | AR003 |
| assembly-mismatch | skipped | block | AR003 |
| wrong-namespace | failed | block | AR003 |
| conditional-off | success | pass | — |
| allowed-unused | success | pass | — |
| unexpected-use | failed | block | AR005 |
| missing-use | failed | block | AR005 |
| permission-removed | failed | block | AR001, AR004 |
| disabled-analyzers | success | check-failed | AR006 |
| missing-purity | success | check-failed | AR006 |
| swapped-policy | success | check-failed | AR006 |
| suppressed | skipped | check-failed | AR006 |
| clock | failed | block | FC012 |
| callback | success | review | FC012U |
| callback-strict | success | block | FC012U |
| mutable-input | failed | block | IM001 |
| mutable-input-unchecked | success | pass | — |
| mutable-payload | failed | block | DU004, IM001 |
| executable-payload | failed | block | DU005 |
| catch-all | failed | block | DU001, DU002 |
| allow-discard | failed | block | DU001 |
| union-boundary | failed | block | AR001, AR004, DU003 |
| invalid-edge | skipped | check-failed | AR006 |
| invalid-key | skipped | check-failed | AR006 |
| no-policy | skipped | check-failed | AR006 |
| transitive-use | failed | block | AR001 |
| target-missing | success | check-failed | AR006 |
| duplicate-key | skipped | check-failed | AR006 |

## Replays on identical source and project files

| Baseline | Changed policy | Decision before | Decision after |
|---|---|---|---|
| clean | unexpected-use | pass | block |
| allowed-unused | missing-use | pass | block |
| unexpected-use | permission-removed | block | block |
| callback | callback-strict | review | block |
| mutable-input | mutable-input-unchecked | block | pass |
| catch-all | allow-discard | block | block |

Clean Shell execution produced `orders=5 attempts=10 writes=5`. The harness does not execute any mutated application.
