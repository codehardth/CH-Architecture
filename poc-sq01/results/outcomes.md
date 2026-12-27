# POC-SQ01 · Native Community Build findings

[Protocol](../README.md) · [Case matrix](matrix.csv) · [Issue snapshot](native.json) · [Unpaired](unpaired.csv)

Community Build 25.12.0.117093. Sonar way C# (321 active rules) and Sonar way TypeScript (394).

300 of 301 staged cases indexed. 112 scenarios require a different unit of analysis.

Of 202 issues, 191 came from native rules and 11 from Roslyn. Native issue counts by scope: 1 direct, 11 related, 147 other and 32 on support files.

## Cases with at least one finding

Columns overlap. Any counts native rules only. A missing file never counts as a pass.

| POC | Staged | Missing | Any | Direct | Related | Compiler |
|---|---:|---:|---:|---:|---:|---:|
| 01 | 76 | 1 | 68 | 1 | 2 | 3 |
| 03 | 47 | 0 | 10 | 0 | 1 | 2 |
| 06 | 33 | 0 | 31 | 0 | 4 | 6 |
| 07 | 32 | 0 | 16 | 0 | 0 | 0 |
| 08 | 65 | 0 | 5 | 0 | 3 | 0 |
| db01 | 48 | 0 | 6 | 0 | 0 | 0 |
| total | 301 | 1 | 136 | 1 | 10 | 11 |

## Binary expectations and reference decisions

Only indexed cases with a binary oracle enter this table. Reviews remain separate for expected violations (+) and controls (−). The last two columns count exact native matches. A missing native equivalent is a coverage gap, so no native pass or false-negative rate is inferred.

| POC | Violations | Controls | Ref TP | Ref FN | Ref FP | Ref TN | Review + | Review − | Native TP | Native FP |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 01 | 34 | 29 | 30 | 0 | 4 | 18 | 4 | 7 | 0 | 0 |
| 03 | 32 | 14 | 32 | 0 | 0 | 14 | 0 | 0 | 0 | 0 |
| 06 | 16 | 8 | 16 | 0 | 0 | 8 | 0 | 0 | 0 | 0 |
| 07 | 20 | 12 | 20 | 0 | 0 | 12 | 0 | 0 | 0 | 0 |
| 08 | 37 | 22 | 35 | 0 | 0 | 21 | 2 | 1 | 0 | 0 |
| db01 | 28 | 16 | 28 | 0 | 0 | 16 | 0 | 0 | 0 | 0 |
| total | 167 | 101 | 161 | 0 | 4 | 89 | 6 | 8 | 0 | 0 |

Excluded 32 indexed review, opaque or policy-only labels from the binary comparison. Reference decisions use the published outputs of each experiment. See the protocol for mappings and limitations.
