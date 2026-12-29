# Phase 6 observations

[Reproduce](../README.md) · [Expected outcomes](../verify.py) · [Fixture evidence](evidence.json)

## Synthetic controls

The 39 checks use 120 queries across separate snapshots, totaling 219 scoped nodes and 194 normalized edges. Every expected outcome matched, including six intentional unknowns. The two storage scenarios reused by DDD02 and DB05 exercise integration and are counted in both rows. Six additional [regression tests](../test_regressions.py) run separately and are excluded from these counts. The controls do not measure accuracy on independent samples.

| POC | Cases | TP | FP | FN | TN | Unknown | Coverage | Seconds | Peak KiB |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| DDD03 | 6 | 3 | 0 | 0 | 2 | 1 | 83.3% | 6.950 | 90,252 |
| DDD02 | 9 | 5 | 0 | 0 | 3 | 1 | 88.9% | 2.668 | 89,888 |
| DDD05 | 6 | 3 | 0 | 0 | 2 | 1 | 83.3% | 3.451 | 90,240 |
| DB05 | 10 | 5 | 0 | 0 | 4 | 1 | 90.0% | 1.186 | 45,936 |
| DDD04 | 8 | 3 | 0 | 0 | 3 | 2 | 75.0% | 2.056 | 80,812 |

Positive means a proposed upstream edge for DDD03, a conflict suggestion for DDD04, or a detected bypass, cycle or leak for the other checks. A denied write is negative for successful bypass and must match its own denial label. Unknown labels are asserted separately and excluded from the confusion matrix. Coverage is the fraction with a resolved outcome. These metrics apply only to the specified cases.

One Linux run with .NET SDK 10.0.116 after the review fixes. Wall time includes process startup of child tools. Peak is the largest single-process resident set among the driver and its children. Neither measure is a performance budget.

## Private source survey

The following measurements come from the original survey at `8aad03c`. They predate the scanner fixes for conditional properties, enclosing generic arguments and nested declarations. Rerun the survey on the private source before comparing these counts with current output.

The standalone scan took 41.02 seconds with a reported peak of 210,256 KiB. It read 1,302 source files without the benchmark layer map. It retained 1,826 declarations and 6,762 reference observations, skipped nine declarations and counted 4,341 unresolved call or signature observations. There were no syntax errors. This scope excludes tests and selected generated files and uses a reduced reference set.

Nine proposed contexts had both Domain and Application declarations. Six additional namespace seeds had only one side. The partial graph had 689 nodes, 708 edges and 36 queries. Twenty-six reference observations supported nine directed pairs. Three candidates participate in cycles. Four contract declarations had no matched consumer in a different candidate. No contract-based upstream pair could be proposed.

No owner-confirmed labels were available. Precision, recall and true context coverage are unmeasured. This survey cannot establish business ownership, actual dispatch, contractual sharing, organizational patterns or glossary meaning. The four policy experiments have synthetic controls only. The named map, snapshots, source sites and review material stay private.

The [14O rerun](../../../fcis/poc-14o/README.md#phase-6-rerun-against-phase-5) used the original benchmark scope and remained partial. Its regression comparison is independent of the zero-configuration survey.
