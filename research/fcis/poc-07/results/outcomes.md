# POC-07 · TypeScript architecture checks

[Protocol](../README.md) · [Per-case CSV](decisions.csv) · [Evidence](evidence.json) · [Generated rules](plans.json)

One compiler-checked TypeScript project, 20 forbidden edges and 12 allowed controls. Results count importer files. Only the normal policy contributes to the rates.

| Engine or configuration | TP | FN | TN | FP | Detection | Miss rate | False alarm rate |
|---|---:|---:|---:|---:|---:|---:|---:|
| ArchUnitTS | 20 | 0 | 12 | 0 | 100.0% | 0.0% | 0.0% |
| ts-arch | 14 | 6 | 12 | 0 | 70.0% | 30.0% | 0.0% |
| dependency-cruiser | 20 | 0 | 12 | 0 | 100.0% | 0.0% | 0.0% |
| eslint-plugin-boundaries | 20 | 0 | 12 | 0 | 100.0% | 0.0% | 0.0% |
| ArchUnitTS-default | 14 | 6 | 12 | 0 | 70.0% | 30.0% | 0.0% |
| cruiser-transpiled | 15 | 5 | 12 | 0 | 75.0% | 25.0% | 0.0% |

The last two rows are configuration controls for the same engines.

## Disagreements

- ts-arch missed type-reexport, type-reference, lazy-view, lazy-alias, barrel, named-barrel.
- ArchUnitTS-default missed type-reexport, type-reference, lazy-view, lazy-alias, barrel, named-barrel.
- cruiser-transpiled missed type-only, type-reexport, type-reference, unused-value, aliased-type.

## Policy-only change

The second pass removes ui → infra. The files and tsconfig have the same digest in every run.

| Importer | ArchUnitTS | ts-arch | dependency-cruiser | eslint-plugin-boundaries |
|---|---|---|---|---|
| ui-infra | pass → block | pass → block | pass → block | pass → block |
| allowed-reexport | pass → block | pass → pass | pass → block | pass → block |
| allowed-lazy | pass → block | pass → pass | pass → block | pass → block |
| allowed-index | pass → block | pass → block | pass → block | pass → block |

## Generated policy size

Compact UTF-8 JSON bytes describe the plan passed to each adapter. They exclude the adapter code and third-party packages.

| Adapter | Denied layer pairs | Normal bytes | Flipped bytes |
|---|---:|---:|---:|
| archunit | 3 | 119 | 158 |
| tsarch | 3 | 119 | 158 |
| cruiser | 3 | 424 | 521 |
| boundaries | 3 | 645 | 751 |

## Decisions by importer

| Case | Expected | ArchUnitTS | ts-arch | dependency-cruiser | eslint-plugin-boundaries |
|---|---|---|---|---|---|
| core-infra | block | block | block | block | block |
| core-ui | block | block | block | block | block |
| infra-ui | block | block | block | block | block |
| infra-core | pass | pass | pass | pass | pass |
| ui-core | pass | pass | pass | pass | pass |
| ui-infra | pass | pass | pass | pass | pass |
| same-layer | pass | pass | pass | pass | pass |
| type-only | block | block | block | block | block |
| type-reexport | block | block | pass | block | block |
| type-reference | block | block | pass | block | block |
| unused-value | block | block | block | block | block |
| namespace | block | block | block | block | block |
| default | block | block | block | block | block |
| side-effect | block | block | block | block | block |
| alias | block | block | block | block | block |
| aliased-type | block | block | block | block | block |
| renamed | block | block | block | block | block |
| index-file | block | block | block | block | block |
| nested | block | block | block | block | block |
| tsx-view | block | block | block | block | block |
| lazy-view | block | block | pass | block | block |
| lazy-alias | block | block | pass | block | block |
| barrel | block | block | pass | block | block |
| named-barrel | block | block | pass | block | block |
| allowed-type | pass | pass | pass | pass | pass |
| allowed-reexport | pass | pass | pass | pass | pass |
| allowed-lazy | pass | pass | pass | pass | pass |
| allowed-alias | pass | pass | pass | pass | pass |
| allowed-tsx | pass | pass | pass | pass | pass |
| allowed-index | pass | pass | pass | pass | pass |
| allowed-nested | pass | pass | pass | pass | pass |
| allowed-side | pass | pass | pass | pass | pass |
