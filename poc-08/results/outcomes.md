# POC-08 · Frontend purity

[Method](../README.md) · [Inputs](../cases.yaml) · [Decisions](decisions.csv) · [Diagnostic traces](evidence.json)

## Frontend results

B/R/P counts block, review and pass in that order. The block rate divides blocked effects by all labeled effects. Pure blocks are false alarms under the fixture definitions. An ESLint pass means silence from the selected rules in the entry file.

| Slice | Tool | Effects B/R/P | Effect block rate | Pure B/R/P |
|---|---|---:|---:|---:|
| All frontend | ESLint Functional | 11 / 0 / 19 | 36.7% | 4 / 0 / 15 |
| All frontend | React Hooks purity | 2 / 0 / 28 | 6.7% | 0 / 0 / 19 |
| All frontend | CH candidate | 28 / 2 / 0 | 93.3% | 0 / 1 / 18 |
| Core | ESLint Functional | 9 / 0 / 13 | 40.9% | 3 / 0 / 10 |
| Core | React Hooks purity | 0 / 0 / 22 | 0.0% | 0 / 0 / 13 |
| Core | CH candidate | 20 / 2 / 0 | 90.9% | 0 / 1 / 12 |
| React | ESLint Functional | 2 / 0 / 6 | 25.0% | 1 / 0 / 5 |
| React | React Hooks purity | 2 / 0 / 6 | 25.0% | 0 / 0 / 6 |
| React | CH candidate | 8 / 0 / 0 | 100.0% | 0 / 0 / 6 |

## Outside the frontend rates

The five opaque probes have no known effect label. The eleven database probes include seven Node driver calls, three pure controls and one unresolved interface.

| Slice | CH block | CH review | CH pass |
|---|---:|---:|---:|
| Opaque | 0 | 5 | 0 |
| Driver calls | 7 | 0 | 0 |
| Data controls | 0 | 0 | 3 |
| Repository interface | 0 | 1 | 0 |

## Individual decisions

Trace paths follow the first highest-severity CH finding. Separate ESLint helper diagnostics are in the JSON file.

| Slice | Probe | Truth | Functional | React purity | CH | CH evidence |
|---|---|---|---|---|---|---|
| core | total | pure | pass | pass | pass | — |
| core | round | pure | pass | pass | pass | — |
| core | explicit-time | pure | pass | pass | pass | — |
| core | fixed-date | pure | pass | pass | pass | — |
| core | shadow-clock | pure | pass | pass | pass | — |
| core | copy | pure | pass | pass | pass | — |
| core | fresh-list | pure | block | pass | pass | — |
| core | fresh-alias | pure | block | pass | pass | — |
| core | copy-sort | pure | pass | pass | pass | — |
| core | pure-import | pure | pass | pass | pass | — |
| core | unused | pure | pass | pass | pass | — |
| core | helper-local | pure | block | pass | pass | — |
| core | clock | effect | pass | pass | block | clock · DateConstructor.now |
| core | clock-alias | effect | pass | pass | block | read · DateConstructor.now |
| core | entropy | effect | pass | pass | block | sample · Math.random |
| core | uuid | effect | pass | pass | block | id · Crypto.randomUUID |
| core | ambient-date | effect | pass | pass | block | today · Ambient new Date() |
| core | http | effect | pass | pass | block | load · fetch |
| core | storage | effect | pass | pass | block | token · Storage.getItem |
| core | storage-write | effect | block | pass | block | save · Storage.setItem |
| core | indexed-db | effect | pass | pass | block | load · IDBFactory.open |
| core | dom | effect | pass | pass | block | title · Document.title |
| core | log | effect | block | pass | block | info · Console.log |
| core | input-list | effect | block | pass | block | change · Mutation of input receiver |
| core | input-alias | effect | block | pass | block | change · Mutation of input receiver |
| core | input-field | effect | block | pass | block | change · Mutation of input receiver |
| core | shared | effect | block | pass | block | publish · Mutation of shared receiver |
| core | import-clock | effect | pass | pass | block | stamp → read · DateConstructor.now |
| core | hidden-storage | effect | pass | pass | block | price → rate → read · Storage.getItem |
| core | helper-input | effect | block | pass | block | size → append · Mutation of input receiver |
| react | render-value | pure | pass | pass | pass | — |
| react | render-time-prop | pure | pass | pass | pass | — |
| react | render-fixed | pure | pass | pass | pass | — |
| react | render-local | pure | block | pass | pass | — |
| react | hook-pure | pure | pass | pass | pass | — |
| react | render-time | effect | pass | block | block | Clock · DateConstructor.now |
| react | render-random | effect | pass | block | block | Random · Math.random |
| react | hook-time | effect | pass | pass | block | useTime · DateConstructor.now |
| react | render-storage | effect | pass | pass | block | Lang · Storage.getItem |
| react | render-props | effect | block | pass | block | Count · Mutation of input receiver |
| react | render-helper | effect | pass | pass | block | Clock → read · DateConstructor.now |
| unknown | callback | opaque | pass | pass | review | value · Unresolved call · read |
| unknown | virtual | opaque | pass | pass | review | value · Unresolved call · p.read |
| unknown | computed | opaque | pass | pass | review | call · Unresolved call · p[key] |
| unknown | recursion | opaque | pass | pass | review | sum · Recursion or traversal limit |
| unknown | uncertain-alias | opaque | block | pass | review | add · Mutation of unknown receiver |
| data | pg-select | effect | pass | pass | block | load · postgres · @types/pg.query |
| data | pg-write | effect | pass | pass | block | save · postgres · @types/pg.query |
| data | pg-helper | effect | pass | pass | block | list → read · postgres · @types/pg.query |
| data | mongo-read | effect | pass | pass | block | load · mongo · mongodb.findOne |
| data | mongo-write | effect | pass | pass | block | save · mongo · mongodb.insertOne |
| data | redis-get | effect | pass | pass | block | load · redis · @redis/client.get |
| data | redis-set | effect | pass | pass | block | save · redis · @redis/client.set |
| data | sql-as-data | pure | pass | pass | pass | — |
| data | filter-as-data | pure | pass | pass | pass | — |
| data | same-name | pure | pass | pass | pass | — |
| data | repo-interface | opaque | pass | pass | review | load · Unresolved call · repo.query |
| core | getter-clock | effect | pass | pass | block | load → stamp · DateConstructor.now |
| core | input-child | effect | block | pass | block | reset · Mutation of input receiver |
| core | shallow-copy | effect | block | pass | review | reset · Mutation of unknown receiver |
| core | map-time | effect | pass | pass | review | times · Unresolved call · xs.map |
| core | map-double | pure | pass | pass | review | doubles · Unresolved call · xs.map |
| react | event-later | pure | pass | pass | pass | — |
| react | render-async | effect | block | pass | block | Bad · fetch |
| react | hook-storage | effect | pass | pass | block | useLang · Storage.getItem |
