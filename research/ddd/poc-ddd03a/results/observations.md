# Phase 7 observations

[Run all five experiments](../README.md) · [Phase 6](../../poc-ddd03/results/observations.md) · [Performance samples](../../../graph/poc-graph06/results.json)

## Private context survey

The scanner read the same 1,302 C# files. The reviewed Phase 6 baseline comes from the reader merged in PR #90. The Phase 7 source observations matched the reviewed baseline byte for byte. The enhanced pass rebound three projects from a fresh 14O capture with zero binding errors in that subset, discarding all layer labels. No architecture configuration or owner decisions were supplied.

| Run | References | Candidates | One-sided seeds | Directed pairs | Cross-group sites | Groups in cycles |
|---|---:|---:|---:|---:|---:|---:|
| Original Phase 6 | 6,762 | 9 | 6 | 9 | 26 | 3 |
| Phase 6 after review | 6,780 | 9 | 6 | 9 | 26 | 3 |
| Phase 7 source only | 6,780 | 9 | 6 | 9 | 26 | 3 |
| Phase 7 with DDD16 build evidence | 6,780 | 10 | 5 | 17 | 117 | 6 |

The scanner fixes added 18 observations without changing the original dependency evidence. The build-assisted map retained all 26 cross-group sites including their locations. It added 91 sites and eight directions. The 117 observations comprise 76 signature references, 35 calls and six property accesses. No matched cross-group contract establishes upstream direction. The source reader still reports 4,341 unresolved call or signature observations.

The original namespace seeds assigned 680 distinct types to nine groups. The graph-only partition assigned 1,062 types to 280 communities. The hybrid assigned 703 types to ten groups. It filled 22 previously unassigned types and brought a previously one-sided declaration into scope. The proposed tenth group relies on one inferred repository association with a log. A shared technical responsibility is a plausible alternative and requires review.

The extended graph recorded 788 nodes, 897 edges and 40 queries versus 689 nodes, 708 edges and 36 queries. It includes 39 root proposals, 11 child links and 25 repository links. These are unconfirmed, with no claim of equivalent type eligibility to the DDD16 labeled baseline. The graph comparison classified 99 additional nodes, 106 additional logical relations and three evidence changes. Both snapshots are partial. The input source did not change. This measures detector behavior and establishes no architecture regression.

The separate domain-only sample had 160 files. It produced 32 graph communities and no paired contexts. A missing application layer remains insufficient evidence. The main survey review packet includes 1,824 distinct types, 17 DDD02 directions, 17 DDD03 directions, 2,396 DDD04 term usages and 679 DDD05 domain imports. No production SQL execution evidence was available for DB05. No owner-labeled accuracy is reported.

## Second full codebase

The independent [modular sample](https://github.com/kgrzybek/modular-monolith-with-ddd/tree/91c8ef24b4cb6ef558c95d8267fa07d68c7059f8) was scanned as source only, without executing its build. The [documented structure and inter-module rules](https://github.com/kgrzybek/modular-monolith-with-ddd/blob/91c8ef24b4cb6ef558c95d8267fa07d68c7059f8/README.md#31-high-level-view) informed a separate structural proxy. Directory labels were excluded from the detector. The proxy covers 574 declared types across five modules, among 914 files scanned. Counts compare unordered pairs among those 574 types.

| Method | Assigned | TP | FP | FN | TN | Unresolved pairs | Pair coverage |
|---|---:|---:|---:|---:|---:|---:|---:|
| Phase 6 namespace | 427 | 8,928 | 0 | 25,294 | 56,729 | 73,500 | 55.31% |
| Graph communities | 564 | 2,078 | 87 | 48,596 | 108,005 | 5,685 | 96.54% |
| Hybrid without build metadata | 574 | 51,552 | 0 | 0 | 112,899 | 0 | 100% |

Namespace prefixes and module directories in this sample are strongly aligned. The hybrid also proposed a sixth group for common building blocks outside the labeled set. All 51 resolved cross-module references in scope targeted integration events. Dynamic calls, other assemblies and unbound sites are outside that check. This single proxy is correlated with namespace design and cannot validate business semantics or repository recognition. The independent domain-only sample and the modular source survey are separate from the primary solution.

## Graph controls

The incremental reader matched fresh snapshot bytes at all ten revisions including the initial state. Nine timed updates included a no-op, renames, signature edits, lost references, generated changes, deletion and unknown dependency fallback. All nine were faster than the paired clean run on an idle machine. The fallback rebuilds everything, so its 5 ms difference is noise. An earlier sample under concurrent load showed three slower updates. These are short synthetic runs. A separate three-project chain checks transitive rebuilds, namespaces without a layer name and unreadable source.

Graph diff exercised 23 node, edge and path changes. Across 100 queries on three survey snapshots, the original and optimized traversals returned byte-identical results. For a 256-node complete directed graph with 65,280 edges, the median query took 35.26 ms before the change and 3.40 ms after it. The p99 moved from 70.50 ms to 13.65 ms. Both runs used the same idle machine, and both are inside the 500 ms research target. Reload took about 2.2 seconds on either side. These samples replace an earlier pair of 1,655.46 ms and 412.10 ms that was recorded under concurrent load.

The [14O replay](../../../fcis/poc-14o/README.md#phase-7-rerun-against-phase-6) was byte-identical to Phase 6 and remained partial at 16 of 17 projects built and rebound. The imported graph used 7,604 nodes and 25,229 edges. These timings were recorded under other load and were not repeated in review. Its median cold import was 4,084.77 ms, reload 2,857.29 ms, index build 107.88 ms and peak RSS 294.59 MiB. The 0.2162 ms p99 is for one warm query returning a single match. The separate replay checked reachability for all 1,238 source queries.
