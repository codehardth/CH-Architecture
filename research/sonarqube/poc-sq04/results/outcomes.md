# POC-SQ04 · SonarQube and ch-arch on the same code

[Experiment](../README.md) · [Evidence](evidence.json) · [Matching rules](../match.py)

SonarQube Community Build 26.12.0.136340. 109 labeled C# cases with 51 violations and 37 clean controls. The other cases are opaque or policy choices and are not scored.

## Violations found

A SonarQube finding counts only when its rule states the same cause on the same line. The cases were used to develop ch-arch, so they cannot show what ch-arch misses.

| SonarQube profile | Active C# rules | Violations found by SonarQube | Found by ch-arch | Only ch-arch | Only SonarQube |
|---|---:|---:|---:|---:|---:|
| Sonar way core | 121 | 0 | 51 | 51 | 0 |
| Sonar way comprehensive | 324 | 0 | 51 | 51 | 0 |
| all rules | 459 | 10 | 51 | 41 | 0 |

ch-arch blocked 49 of the 51 violations and sent 2 to review. On the 37 clean controls it blocked 11 and sent 2 to review. SonarQube reported a restricted cause on 1, 1, 1 of them, in the order of the table.

## Why the line alone is not enough

| SonarQube profile | SonarQube findings | Imported .NET build messages | ch-arch findings that share a line | Share the line and the cause |
|---|---:|---:|---:|---:|
| Sonar way core | 2 | 11 | 2 of 102 | 2 |
| Sonar way comprehensive | 119 | 11 | 17 of 102 | 2 |
| all rules | 499 | 11 | 69 of 102 | 12 |

Rules with the same cause, all rules active: S106 (1), S1449 (1), S2245 (1), S4056 (1), S6354 (8).

## Bringing ch-arch findings into SonarQube

| Setup | Build | Analysis | ch-arch findings stored | With file and line | Stored twice | SonarQube findings unchanged |
|---|---|---|---:|---:|---:|---|
| Package installed, normal build | failed | none | 0 | 0 | 0 | no analysis |
| Package installed, findings lowered to information | succeeded | uploaded | 101 | 101 | 0 | yes |
| SARIF report only | succeeded | uploaded | 102 | 101 | 0 | yes |
| Both | succeeded | uploaded | 203 | 101 | 101 | yes |

ch-arch itself reported 102 findings. The default Quality Gate returned OK for every uploaded analysis, including those that hold blocking ch-arch findings.
