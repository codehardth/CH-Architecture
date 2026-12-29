# POC-DDD16 · Real-world DDD benchmark

[Runner](Program.cs) · [Scorer](score.py) · [Synthetic model](fixtures/Clinic.cs) · [Intended design](fixtures/labels.json) · [Counts](results/evidence.json) · [CI](../../../.github/workflows/poc-ddd.yml)

How do the DDD01 and DDD06–07 readers score on a real solution? The benchmark runs them on a [POC-14O](../../fcis/poc-14o/README.md) capture and compares the output with roles stated in the team's own documents. Product rules are unaffected.

## First sample

The rules were changed after studying this private solution. Its Domain, Application, Infrastructure, Web and Adapters projects were scanned with zero binding errors. Tests and AppHost were not scanned. The capture has the same file, call, path and effect totals as the published 14O Phase 4 run. The source archives were not compared by checksum.

| Rule, private sample | Run | Correct | False positive | Miss | Unresolved | True negative | Unlabeled |
|---|---|---:|---:|---:|---:|---:|---:|
| Child ownership (DDD06D) | Baseline | 3 | 0 | 1 | 17 | 0 | 6 |
| | Current | 16 | 0 | 1 | 4 | 0 | 6 |
| Root by lifecycle (DDD06) | Baseline | 0 | 0 | 17 | 0 | 22 | 41 |
| | Current | 15 | 0 | 2 | 0 | 22 | 41 |
| Root by marker (DDD06A) | Both | 14 | 0 | 3 | 0 | 22 | 41 |
| Context (DDD01) | Both | 21 | 2 | 0 | 5 | 0 | 1,696 |

The two root rules together find 16 of the 17 documented roots. The remaining root has no marker and no observed state change. The lifecycle rule also proposes eight types without a label. A person still has to confirm every proposal.

DDD07 leaves all 55 observed collection writes in review until ownership is approved. With the confirmed edges approved, it allowed seven writes at baseline and 20 now. An edge counts here only when its owner is proposed as a root.

These counts are no independent test, because both changes were made after reading the gaps in this same sample.

## Second sample

A different private solution was scanned with the merged rules and no further changes. Its labels were written from team documents and code comments, then frozen before the first detector run. All ten projects built. The six outside the test layer were scanned with zero binding errors.

| Rule, second sample | Run | Correct | False positive | Miss | Unresolved | True negative | Unlabeled |
|---|---|---:|---:|---:|---:|---:|---:|
| Child ownership (DDD06D) | Baseline | 7 | 0 | 0 | 6 | 1 | 1 |
| | Current | 12 | 0 | 0 | 1 | 1 | 1 |
| Root by lifecycle (DDD06) | Baseline | 0 | 0 | 13 | 0 | 15 | 3 |
| | Current | 12 | 0 | 1 | 0 | 15 | 3 |
| Root by marker (DDD06A) | Both | 10 | 0 | 3 | 0 | 15 | 3 |

The two root rules together find all 13 labeled roots. Three of them lack the marker, and one has no observed state change. The unresolved child is supplied by the caller of a factory, so review is intended. The lifecycle rule also proposes one type outside the candidate set, which the documents call a root. With the confirmed edges approved, DDD07 allowed 14 of 25 collection writes at baseline and 18 now.

The labels cover 28 of 31 candidate types and have not been confirmed by a domain owner. The documents name no contexts, so DDD01 was not scored. The same person selected both solutions, and both use an explicit DDD style with repositories. Code without those conventions remains untested.

## What changed

| Shape | Example | Baseline | Current |
|---|---|---|---|
| Child held in a local, added, then used again | `Visit.Write` | Unresolved | Child |
| Factory adds through a local owner | `Bill.Create` | Unresolved | Child |
| Private method receives a new child from its callers | `Referral.Append` | Unresolved | Child |
| Root without a marker, saved with `AddAsync` | `Visit` | Missed by both root rules | Lifecycle root |
| Events in their own namespace | `Care.Events` | Proposed as a context | Unchanged |
| Log that inherits the root base class | `AccessLog` | False root | Unchanged |
| Child supplied by the caller, or retained elsewhere | `Roster`, `Plan` | Unresolved, as intended | Unchanged |

[DDD06D](../poc-ddd06d/README.md) now follows a new child to one Add call and stops at any use that could keep it elsewhere. [DDD06](../poc-ddd06/README.md) accepts `Add`, `AddAsync` or `SaveAsync` on an interface named `I…Repository`. The four labeled edges that remain unresolved in the first sample each have a public method that adds a child supplied by the caller.

The false root is a risk shown by the synthetic model. The private documents do not say whether similar logs are roots, so those types are unlabeled.

## Reading the counts

- **Labels.** In the first sample, 39 of 80 candidate types have an explicit role in design documents or code comments. The other 41 stay unlabeled. Inheritance was never used as a label because the marker rule reads it. The labels were collected from the documents and have not been confirmed by a domain owner.
- **Selection.** Candidates are persisted types and types held in an observed collection. Documented types may be better designed than the rest, so these counts do not estimate precision or recall for the whole solution.
- **Contexts.** In the first sample, only one namespace has a documented context. The remaining 1,696 rows are unlabeled.
- **Ownership.** Each owner, collection and child edge counts once. A documented child with no supported collection is a miss. Unresolved means the edge was found without enough proof.
- **Scope.** DDD02–05 and DDD08–15 were not measured here.

## Run

From this directory with .NET SDK 10.0.1xx and Python 3.12

```sh
dotnet build -c Release
python3 -B verify.py
```

The verifier checks the synthetic counts against the recorded evidence. It edits the model to break each ownership step and each part of the repository signal, and expects the proposal to disappear. It also checks generated files, partial types, incomplete builds and invalid labels. Use `--write` only for an intentional update.

For a trusted private solution, [capture a manifest](../../fcis/poc-14o/README.md#measure-a-trusted-checkout), write labels in the format of [labels.json](fixtures/labels.json), and keep every file outside Git.

```sh
dotnet bin/Release/net10.0/Ddd16.dll "$PRIVATE/manifest.json" --layers Domain,Application > "$PRIVATE/ddd.json"
python3 -B score.py "$PRIVATE/ddd.json" "$PRIVATE/labels.json" --model "$PRIVATE/model.json"
dotnet bin/Release/net10.0/Ddd16.dll "$PRIVATE/manifest.json" --layers Domain,Application --model "$PRIVATE/model.json" > "$PRIVATE/reviewed.json"
```

The runner exits 2 when a scanned project failed to build or bind. The scorer prints counts without type names. The model file contains names and stays private.
