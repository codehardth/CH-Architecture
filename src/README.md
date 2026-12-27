# CH.Purity

The Functional Core purity analyzer, extracted from [POC-03](../poc-03/Purity/CoreAnalyzer.cs) and [POC-05](../poc-05/Engine/CallIndex.cs) so that it can change without disturbing recorded evidence. The POCs keep their own copies. The POC-04 gate and the POC-05 scanner do not use this project yet.

- `CoreAnalyzer` reports FC012 (block) and FC012U (review) inside one compilation.
- `CallIndex` attributes those findings to method bodies and links calls across assemblies.
- `CallGraph.Trace` returns the verdict for an entry point with the shortest path to each finding.

## Test

.NET SDK 10 or later. Roslyn is taken from the SDK, so nothing is restored from NuGet.

```bash
cd src
dotnet run --project CH.Purity.Tests -c Release                # verify
dotnet run --project CH.Purity.Tests -c Release -- --explain   # show why pure cases do not pass
dotnet run --project CH.Purity.Tests -c Release -- --update    # accept new verdicts
```

The suite covers the 76 inputs of POC-01, the 33 entry points of POC-05 and the procurement [fixtures](CH.Purity.Tests/Fixtures). Fixtures are analyzed and never executed. To add a case, add a public static method to `Pure`, `Effects` or `Unknown`.

Two checks run on every case.

1. The verdict equals the one recorded in [verdicts.csv](CH.Purity.Tests/verdicts.csv). A change in behaviour shows up in review as a diff of that file.
2. Only code labelled pure may pass. Exceptions are listed in [known-gaps.txt](CH.Purity.Tests/known-gaps.txt). `--update` does not touch that list.

The cases are hand-written. They catch regressions and say nothing about detection rates on real projects.

## Adversarial purity tests

The same command also indexes [Adversarial.Core](CH.Purity.Tests/Fixtures/Adversarial.cs) separately.
Each public entry on Cases declares its exact expected verdict in its name.
Block requires an FC012 path, Review requires unresolved evidence without a block, and Pass is a control.
Neither the snapshot update nor the historical gap list can approve a mismatch.
Fixtures are compiled in memory and never executed. Successful checks cover these examples only.
