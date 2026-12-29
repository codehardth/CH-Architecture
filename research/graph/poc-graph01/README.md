# POC-GRAPH01 · Unified Architecture Graph Model

[Model](Core/Model.cs) · [Imports](Imports.cs) · [Traversal](../poc-graph02/README.md) · [Snapshot](../poc-graph03/README.md) · [Checks](verify.py) · [Evidence](results/evidence.json) · [CI](../../../.github/workflows/poc-graph.yml)

A repository can persist a child whose owner is known. Which source locations support that conclusion? In the [synthetic Billing sample](fixtures/billing.txt), query `Persists` followed by reverse `Owns` from LineStore. It reaches Invoice via Line. The same query from InvoiceStore finds no parent. The path supplies evidence for a future DDD10 check. Whether the write violates a rule depends on the approved model and actual persistence adapter.

## Reproduce

Use a full checkout with .NET SDK 10.0.1xx and Python 3.12. Start here, in `research/graph/poc-graph01`.

```sh
dotnet build -c Release
dotnet build ../../fcis/poc-14k -c Release
dotnet restore ../../ddd/poc-ddd01 --locked-mode
dotnet build ../../ddd/poc-ddd01 -c Release --no-restore
python3 -B verify.py
```

Verification generates fresh synthetic 14O and DDD reports. It checks a common snapshot, nine Billing queries, 25 invalid document or query cases, virtual dispatch, legacy reports, missing or inconsistent witness sites, isolated entities and uncertain ownership. Use `--write` only to update the synthetic evidence after assertions pass.

To try the graph CLI directly after building Graph.csproj, run

```sh
mkdir -p .work
tool=bin/Release/net10.0/Graph.dll
dotnet "$tool" pack fixtures/billing.json > .work/billing.json
dotnet "$tool" query .work/billing.json fixtures/queries.json | python3 -m json.tool
dotnet "$tool" unpack .work/billing.json > .work/facts.json
```

## Contract

A document describes one dataset at one revision. A node key is the case-sensitive tuple of kind, scope and name, following [DISC01](../../discovery/poc-disc01/README.md). Billing.Line and Orders.Line remain distinct. Explicit node declarations preserve isolated projects. The model checks legal endpoint kinds. Every edge has a source, a relative file, a source locator (one-based line and column or JSON Pointer), a status and a detail. Multiple observations of one relationship survive normalization.

| Status | Meaning |
|---|---|
| Observed | Direct evidence from the stated source, such as a statically bound call site |
| Confirmed | Explicitly supplied as confirmed by the input author |
| Inferred | A proposed relationship supported by indirect evidence |
| Unresolved | Evidence exists but the relationship is uncertain |

Confirmed is a supplied label. The tool does not authenticate reviewers. The graph Core validates relation shapes and traverses materialized adjacency lists under CH.Purity. The executable reads files, projects facts and indexes them. No graph server or product CLI change is required.

## Import existing reports

Use trusted, already verified outputs. Keep named reports, queries and snapshots private. The labels below must describe the same actual analysis scope. The CLI cannot derive or verify them from the two input formats.

```sh
dotnet "$tool" import 14o "$PROBE_JSON" "$DATASET" "$REVISION" > .work/calls.json
dotnet "$tool" import ddd "$DISCOVERY_JSON" "$DATASET" "$REVISION" > .work/ownership.json
dotnet "$tool" join .work/calls.json .work/ownership.json > .work/both.json
```

- [14O](../../fcis/poc-14o/README.md) supplies evaluated project references, cross-project calls, effects and intermediate calls in reported witnesses. A reference locator points into the source report under the logical name `report.json`. Method scope is the assembly. Project and method views remain separate. Witnesses must begin at a reported remote call, have connected steps and end at an inventoried effect. Every remote step must match a `crossCalls` entry including its exact site and traversal flag. Only local calls may add intermediate sites. Unknown references remain unresolved. Failed builds, unbound invocations and incomplete input prevent a complete flag.
- Calls that 14O excludes from traversal, including virtual dispatch, remain visible as `Unresolved` and give `review: true` on paths through them. For older reports without `traversable`, a remote call needs a validated witness at that site to count as observed. Reimport the producer report to refresh older snapshots.
- [DDD06D](../../ddd/poc-ddd06d/README.md) supplies collection observations from `ch.ddd.discovery/1`. Entities are retained as scoped Type nodes even when `ownership` is empty. Type-to-type ownership remains inferred or unresolved, even with a reviewed input. This limited projection always reports partial coverage. No root approval, cascade write or commit is inferred.
- Joining combines evidence by exact key. Matching display names across node kinds create no links. The projection preserves selected evidence only. Keep the producer reports for review. DISC01 provider facts, runtime dispatch and other intra-project calls are outside this import.

## Private 14O replay

After building, `python3 -B replay14o.py "$PROBE_JSON"` checks a local report and prints counts. The [Phase 4](../../fcis/poc-14o/README.md#phase-4-comparison) report yielded 7,604 nodes and 25,229 distinct edges. They include 22 project references, 22,909 call observations (22,842 cross-project and 67 additional within-project sites) and 2,298 effects. Coverage stayed partial.

After reload, every original call and effect location in the projection was present. Queries from all 1,238 distinct starts reached the expected effect categories for 2,236 original witnesses. This tests reachability and the set of evidence sites. Multiple original paths may share an endpoint and the query returns a shortest witness per evidence class. The replay reused the existing report and did not rebuild the private solution.

## Strategic design extension

[Phase 6](../../ddd/poc-ddd03/README.md) adds Contract, ExternalDto, Command and Term nodes. The [model](Core/Model.cs) defines the allowed endpoints. DependsOn points from a consumer to its dependency. UpstreamOf points from a contract provider to a consumer. Exposes and Consumes retain the exact contract. Imports distinguishes direct type use from Calls. Translates links an external representation to a model type. OwnsData and SharesWith carry ownership and sharing evidence. UsesTerm links a scoped declaration to its vocabulary. Contains now also supports methods, types, commands and events under a context. [Snapshot versions](../poc-graph03/README.md) preserve legacy shapes.
