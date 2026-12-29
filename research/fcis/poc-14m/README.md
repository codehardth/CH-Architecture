# POC-14M · Business logic leakage

[Handlers](Program.cs) compile the original [AI02 decision](../../ai/poc-ai02/Domain.cs) directly. Ten USD-cent inputs bracket the threshold and the upper safe-integer limit. For each quote the second call preserves every input except the review flag. A handler that ignores the inversion or changes the normal decision is flagged.

| Handler | Ordinary discrepancies / 10 | Ignored inversions / 10 | Result |
|---|---:|---:|---|
| Forward unchanged | 0 | 0 | Pass |
| Forward via alias | 0 | 0 | Pass |
| Recompute threshold | 0 | 10 | Block |
| Override the threshold case | 0 | 1 | Block |
| Recompute with inclusive comparison | 1 | 10 | Block |

[Run the suite](../poc-14k/README.md#run-all-six-experiments) or use `dotnet run -c Release` here. This behavioral probe tests handlers on selected values. It cannot establish general equivalence or attribute every ignored decision to a duplicated rule.
