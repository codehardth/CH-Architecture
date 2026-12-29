# POC-DDD16 · Real-world DDD benchmark

[Runner](Program.cs) · [Scorer](score.py) · [Synthetic model](fixtures/Clinic.cs) · [Intended design](fixtures/labels.json) · [Counts](results/evidence.json) · [CI](../../../.github/workflows/poc-ddd.yml)

How do the DDD01 and DDD06–07 readers score on a real solution? This baseline runs them unchanged on a [POC-14O](../../fcis/poc-14o/README.md) capture and compares the output with roles stated in the team's own documents. Product rules are unaffected.

## Results

The private sample is one solution. Its Domain, Application, Infrastructure, Web and Adapters projects were scanned with zero binding errors. Tests and AppHost were not scanned. The capture has the same file, call, path and effect totals as the published 14O Phase 4 run. The source archives were not compared by checksum.

| Rule, private sample | Correct | False positive | Miss | Unresolved | True negative | Unlabeled |
|---|---:|---:|---:|---:|---:|---:|
| Root by marker (DDD06A) | 14 | 0 | 3 | 0 | 22 | 41 |
| Root by lifecycle (DDD06) | 0 | 0 | 17 | 0 | 22 | 41 |
| Child ownership (DDD06D) | 3 | 0 | 1 | 17 | 0 | 6 |
| Context (DDD01) | 21 | 2 | 0 | 5 | 0 | 1,696 |

DDD07 left all 55 observed collection writes in review. After the three confirmed ownership edges were approved, it allowed seven and kept 48 in review.

## What the gaps look like

The synthetic model reproduces each shape with invented names.

| Shape | Example | Baseline |
|---|---|---|
| Child held in a local, added, then used again | `Visit.Write` | Unresolved ownership |
| Factory adds through a local owner | `Bill.Create` | Unresolved ownership |
| Private method receives a new child from its callers | `Referral.Append` | Unresolved ownership |
| Root without a marker, saved with `AddAsync` | `Visit` | Missed by both root rules |
| Events in their own namespace | `Care.Events` | The namespace is proposed as a context |
| Log that inherits the root base class | `AccessLog` | False root |
| Child supplied by the caller, or retained elsewhere | `Roster`, `Plan` | Correctly left unresolved |

The false root is a risk shown by the synthetic model. The private documents do not say whether similar logs are roots, so those types are unlabeled.

## Reading the counts

- **Labels.** 39 of 80 candidate types have an explicit role in design documents or code comments. The other 41 stay unlabeled. Inheritance was never used as a label because the marker rule reads it. The labels were collected from the documents and have not been confirmed by a domain owner.
- **Selection.** Candidates are persisted types and types held in an observed collection. Documented types may be better designed than the rest, so these counts do not estimate precision or recall for the whole solution.
- **Contexts.** Only one namespace has a documented context. The remaining 1,696 rows are unlabeled.
- **Ownership.** Each owner, collection and child edge counts once. A documented child with no supported collection is a miss. Unresolved means the edge was found without enough proof.
- **Scope.** DDD02–05 and DDD08–15 were not measured here.

## Run

From this directory with .NET SDK 10.0.1xx and Python 3.12

```sh
dotnet build -c Release
python3 -B verify.py
```

The verifier checks the synthetic counts against the recorded evidence. It also checks generated files, partial types, incomplete builds and invalid labels. Use `--write` only for an intentional update.

For a trusted private solution, [capture a manifest](../../fcis/poc-14o/README.md#measure-a-trusted-checkout), write labels in the format of [labels.json](fixtures/labels.json), and keep every file outside Git.

```sh
dotnet bin/Release/net10.0/Ddd16.dll "$PRIVATE/manifest.json" --layers Domain,Application > "$PRIVATE/ddd.json"
python3 -B score.py "$PRIVATE/ddd.json" "$PRIVATE/labels.json" --model "$PRIVATE/model.json"
dotnet bin/Release/net10.0/Ddd16.dll "$PRIVATE/manifest.json" --layers Domain,Application --model "$PRIVATE/model.json" > "$PRIVATE/reviewed.json"
```

The runner exits 2 when a scanned project failed to build or bind. The scorer prints counts without type names. The model file contains names and stays private.
