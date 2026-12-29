# POC-14E · Entity discovery and classification

[Phase 1 results](results/replay.json) · [Classifier](Entities.cs) · [Synthetic labels](labels.json) · [Mutation preview](../poc-14f/README.md) · [Marker configuration](../../ddd/poc-ddd06b/README.md)

The discovery executable reads the C# graph once. The Shell binds symbols and gathers facts with physical file and line locations. The analyzer-checked Core ranks concrete classes by evidence. Approval is a separate input to the mutation preview. This research tool never edits policy or changes Product enforcement.

## Reproduce

From the repository root with a .NET 10.0.1xx SDK and Python 3.12 run the following commands.

```sh
cd research/ddd/poc-ddd01
dotnet restore --locked-mode
dotnet build -c Release --no-restore
python3 verify.py
python3 phase1.py
python3 -m unittest discover -s ../../fcis/poc-14f
dotnet bin/Release/net10.0/Discovery.dll ../poc-ddd06c/fixtures
```

Each signal contributes once. The score orders the review queue. It has no probabilistic interpretation.

| Signal | Weight |
|---|---:|
| Id property, including an inherited one | 2 |
| Entity family base or IEntity interface | 3 |
| Observed state transition | 1 |
| Key on an instance field or non-indexed instance property, or Table on the type | 3 |
| Owned child or collection owner | 1 |
| Save contract | 1 |
| Conventional or configured root marker | 3 |

Three points suggest an entity. An explicit value-object base, interface or ComplexType annotation indicates a value object unless competing evidence requires review. Other types remain uncertain. Fluent ORM mappings, keys defined solely in the database, factories, generated code and complex project graphs remain outside this experiment. Scores do not grant exceptions.

The synthetic zero-configuration oracle covers eight positive types and five controls including value objects and an ID-only projection. It recorded zero misses and zero incorrect suggestions. Labels are independent of discovery output. The private lists below are experimental inputs and cannot establish precision or recall.

## Real Domain replay

The [14H protocol](../poc-14h/README.md) ran on 160 original C# files. The source archive checksum matched its reference summary. Both analyzer packages used SDK 10.0.116 with one byte-identical CLI package built with 11.0.101 from fc71a8d. Each policy ran three times per analyzer, 18 scans in total. The original c67f7f8 analyzer reproduced all 864 reference diagnostics. The installed current analyzer produced 820 per policy. All 682 original errors or entity reviews remained visible, including 90 clock reads and 26 ID creations. All current sites, messages and severities matched the separate post-PR-72 reference.

| Policy | Current errors | Current entity reviews | Unresolved | Original → current median seconds | Original → current median peak MiB |
|---|---:|---:|---:|---:|---:|
| Strict | 713 | 0 | 107 | 10.918 → 12.996 | 484.3 → 492.6 |
| Pragmatic 26 | 300 | 413 | 107 | 11.954 → 11.560 | 493.0 → 484.1 |
| Pragmatic 27 | 252 | 461 | 107 | 10.933 → 13.378 | 484.0 → 490.7 |

All policies still block. All six timing and memory comparisons passed their 1.5× baseline budgets. These costs measure installed checks on a shared runner. Discovery and the 14F projection run separately. The difference from the historical analyzer includes the changes in PR 72. Phase 1 leaves the installed analyzer and CLI unchanged.

The replay targets the Domain project only. The separate 17-project archive matched the pinned inventory. Its original build failed and this run makes no cross-layer coverage claim.

The research CLI read the original uninstrumented SDK project with its implicit usings. Of 98 concrete types, 30 were entity candidates, 17 had value-object signals and 51 remained uncertain. All 26 and 27 listed types were suggested. The three suggestions beyond the expanded list need owner review. A separate root-marker trial changed ten candidates to declared roots while leaving all 566 write previews identical. A type may be an entity without being a root. No real domain owner approvals are inferred.
