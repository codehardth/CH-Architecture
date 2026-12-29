# POC-14H · Real-world benchmark and regression

The public test uses [14 tuple and formatting cases](../poc-14i/Cases.cs) and [26 collection and policy cases](../poc-14j/Cases.cs). Each case labels a physical line before analysis. The verifier rejects findings on unlabeled lines, checks severity and multiplicity, and compares both installed policies. The Strict run omits an explicit override. The Pragmatic run approves only Shop.Order.

## Public regression

Run from the repository root with the two product packages in a local feed, Python 3.12 and SDK 11.0.101. The product workflow builds the analyzer with 10.0.1xx.

```sh
python3 -m unittest discover -s research/fcis/poc-14h
python3 research/fcis/poc-14h/check.py --feed dist
python3 research/fcis/poc-14b/compare.py --feed dist
(cd src && dotnet run --project CH.Purity.Tests -c Release)
```

[Recorded controls](results/controls.json) compare packages built from the original product at c67f7f8, the tuple change alone and then both changes. Use a feed from the desired revision with `--observe /tmp/observed.json` for historical measurements. Normal verification always checks the final labels.

| Stage | Exact cases per profile | False alerts on clean cases | Missed required blocks, Strict | Missed required blocks, Pragmatic | Silent review cases |
|---|---:|---:|---:|---:|---:|
| Original | 11/40 | 9/10 | 5/13 | 5/12 | 0/17 and 0/18 |
| After 14I | 18/40 | 5/10 | 5/13 | 5/12 | 0/17 and 0/18 |
| After 14J | 40/40 | 0/10 | 0/13 | 0/12 | 0/17 and 0/18 |

A missed block includes a warning where the label requires an error. The five cases already had warnings. One explicitly approved scalar write changes severity between policies. The heuristic labels describe these controls only. No private precision or recall estimate is available.

## Private replay

[Phase 1 replay on fc71a8d](../poc-14e/README.md#real-domain-replay) repeats the installed scans and compares [inherited writes](../poc-14f/README.md) separately. The table below preserves the initial experiment.

The Domain sample contains 160 source files. The analyzer package changes between stages. The CLI package stays fixed at 0.1.0-preview.0. The SDK for the consumer and analyzer was 10.0.116 and the CLI build used 11.0.101. Hashes for source, original reports, exact package bytes and policies remain in the local manifests. Raw reports and project identifiers must stay outside Git.

| Stage | Strict errors | Pragmatic errors with 26 / 27 approved types | Entity reviews with 26 / 27 | Unresolved per profile |
|---|---:|---:|---:|---:|
| Original | 682 | 269 / 221 | 413 / 461 | 182 |
| After 14I | 682 | 269 / 221 | 413 / 461 | 162 |
| After 14J | 713 | 300 / 252 | 413 / 461 | 107 |

The comparison preserved all 682 original errors or entity reviews by operation, file, line, column, rule and multiplicity in each profile, including 90 clock reads and 26 ID creation calls. Thirty-one collection calls gained a block. Six of those still require callback review. There are 820 diagnostics per final run, down from 864. All profiles still block.

The harness samples summed process-tree RSS every 50 ms and measures elapsed time for three scans per stage on the same runner. The limit is 1.5 times the initial median for each profile and resource. Shared pages can count more than once. This is a regression signal on one runner.

| Policy | Original median s / MiB | After 14I | After 14J | Limit s / MiB |
|---|---:|---:|---:|---:|
| Strict | 20.324 / 491.1 | 17.116 / 497.1 | 15.464 / 489.6 | 30.49 / 736.65 |
| Pragmatic 26 | 21.712 / 489.3 | 21.840 / 503.7 | 15.800 / 488.2 | 32.57 / 733.95 |
| Pragmatic 27 | 17.361 / 487.5 | 28.568 / 501.3 | 24.864 / 499.1 | 26.04 / 731.25 |

The 14I-only run for 27 types exceeded the elapsed-time limit during concurrent builds. An isolated three-scan retry measured 15.233 s and 493.0 MiB with unchanged diagnostics. Keep both measurements. Final medians passed all six comparisons.

### Local protocol

Use trusted copies. The Domain input is the original instrumented single-project directory. Its reference directory contains summary.json, three reports and matching YAML files named strict, pragmatic and pragmatic-plus. Install psutil for local sampling. Supply separate feeds containing exactly one CLI and analyzer pair. Use the same CLI package bytes as the baseline and vary only the analyzer. The verifier recomputes both limits from the three original samples for each profile. It rejects incomplete coverage, grouped diagnostics and changes in severity. Each run creates a new output directory. A failed scan leaves an incomplete marker. Exit 1 from the CLI is the expected architecture verdict.

```sh
python3 replay.py "$DOMAIN" "$REFERENCE" "$ORIGINAL_FEED" "$PRIVATE/base"
python3 replay.py "$DOMAIN" "$REFERENCE" "$CANDIDATE_FEED" "$PRIVATE/candidate" --baseline "$PRIVATE/base/metrics.json"
python3 freeze_solution.py "$SOLUTION_TRIAL" "$TRIAL_FEED" "$PRIVATE/solution.lock.json" --freeze
python3 freeze_solution.py "$SOLUTION_TRIAL" "$TRIAL_FEED" "$PRIVATE/solution.lock.json"
```

The second sample's 17-project inventory, source, policies, trial reports, package hashes and build exits were frozen and verified locally. Its original solution build returned 1. Cross-layer execution remains untested and belongs to POC-14O. The inventory command expects the original base, core and out trial directories. It never builds the solution.
