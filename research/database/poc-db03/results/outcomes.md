# POC-DB03 · MongoDB document and schema results

[Experiment](../README.md) · [Clients](../Clients.cs) · [Evidence](evidence.json)

Verified 25 deployments on MongoDB 8.0.40. Pass 7, Block 16, Review 2. 10 controls.

The last column is what a client saw after the snapshot, not a prediction. Each case expects exact findings and one exact outcome.

| # | Deployment | Verdict | Findings | Observed with a real client |
|---|---|---|---|---|
| 1 | one version | Pass | — | read Total=42.5 Currency=THB |
| 2 | two versions side by side | Pass | — | read Total=10 Currency=THB |
| 3 | old reader meets a new field | Block | UnknownField | read failed on an unknown field |
| 4 | new reader requires a field old documents lack | Block | MissingField | read failed on a missing field |
| 5 | same gap without a required mark | Block | SilentDefault | read Total=10 Currency=null |
| 6 | total stored as text and as a number | Block | NoValidator, QueryTypeMismatch | sum 42.5 over 2 documents |
| 7 | same text read by the application | Block | NoValidator | read Total=10 Currency=THB |
| 8 | rollback leaves newer documents | Block | StoredInvalid, UndeclaredVersion | write rejected |
| 9 | documents older than the version field | Block | MissingField, StoredInvalid, MissingVersion | read failed on a missing field |
| 10 | validator still on the old version | Block | WriterRejected | write rejected |
| 11 | optional field written as null | Block | WriterRejected | write rejected |
| 12 | optional field left out | Pass | — | write accepted |
| 13 | int becomes long | Block | WriterRejected | write rejected |
| 14 | strict rule over old documents | Block | StoredInvalid | write rejected |
| 15 | moderate rule over old documents | Review | LegacyInvalid | update accepted |
| 16 | moderate rule still checks inserts | Pass | — | write rejected |
| 17 | violations only logged | Block | ValidatorNotEnforced | write accepted |
| 18 | properties without required | Block | ValidatorAdmits | write accepted |
| 19 | property names in the wrong case | Block | ValidatorAdmits | write accepted |
| 20 | rule outside the model | Review | UnsupportedValidator | write rejected |
| 21 | write that bypasses the rule | Pass | — | bypass accepted |
| 22 | old version saves the whole document | Block | LostOnSave | write rejected |
| 23 | same save, version number rewritten | Block | LostOnSave | Currency lost |
| 24 | old version keeps unknown fields | Pass | — | Currency kept |
| 25 | old version updates one field | Pass | — | update accepted |

## Checker controls

- No declared version: CheckFailed
- Writer on an undeclared version: CheckFailed
- Same reader twice: CheckFailed
- More shapes than documents: CheckFailed
- Unknown validation level: CheckFailed
- Only some documents scanned: Review
- Validation switched off: Block
- Stored order reversed: Pass
- Empty collection: Pass
- Driver and model agree on 8664 reads
