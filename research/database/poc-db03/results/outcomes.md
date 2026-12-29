# POC-DB03 · MongoDB document and schema results

[Experiment](../README.md) · [Clients](../Clients.cs) · [Evidence](evidence.json)

Verified 40 deployments on MongoDB 8.0.40. Pass 9, Block 27, Review 4. 14 controls. The live run judged 3028 documents the same as the server.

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
| 10 | type the reader cannot convert | Block | NoValidator, UnreadableType | read failed on a type |
| 11 | null stored in a required text | Block | NoValidator, SilentDefault | read Currency=null |
| 12 | null stored where the class has a default | Block | NoValidator, SilentDefault | read Currency=null |
| 13 | version number stored as long | Pass | — | update accepted |
| 14 | validator still on the old version | Block | WriterRejected | write rejected |
| 15 | optional field written as null | Block | WriterRejected | write rejected |
| 16 | optional field left out | Pass | — | write accepted |
| 17 | optional field unknown to the rule | Block | WriterRejected | write rejected |
| 18 | dates and object ids | Pass | — | write accepted |
| 19 | int becomes long | Block | WriterRejected | write rejected |
| 20 | strict rule over old documents | Block | StoredInvalid | write rejected |
| 21 | moderate rule over old documents | Review | LegacyInvalid | update accepted |
| 22 | moderate rule still checks inserts | Pass | — | write rejected |
| 23 | violations only logged | Block | ValidatorNotEnforced | write accepted |
| 24 | properties without required | Block | ValidatorAdmits | write accepted |
| 25 | property names in the wrong case | Block | ValidatorAdmits | write accepted |
| 26 | version field not required | Block | ValidatorAdmits | write accepted |
| 27 | open rule with a strict reader | Block | ValidatorAdmits | write accepted |
| 28 | rule allows text in a summed field | Block | ValidatorAdmits | sum 42.5 over 2 documents |
| 29 | readers only | Block | ValidatorAdmits | write accepted |
| 30 | rule nested inside a property | Review | UnsupportedValidator | write rejected |
| 31 | rule outside the model | Review | UnsupportedValidator | write rejected |
| 32 | write that bypasses the rule | Pass | — | bypass accepted |
| 33 | old version saves the whole document | Block | LostOnSave, SaveRejected | write rejected |
| 34 | same save, version number rewritten | Block | LostOnSave | Currency lost |
| 35 | new version saves an old document | Block | SaveRejected | write rejected |
| 36 | moderate rule and a whole save | Review | LegacyInvalid | Currency kept |
| 37 | raised version meets a strict old reader | Block | UnknownField | read failed on an unknown field |
| 38 | whole save beside a nested document | Block | NoValidator | Currency kept |
| 39 | old version keeps unknown fields | Pass | — | Currency kept |
| 40 | old version updates one field | Pass | — | update accepted |

## Checker controls

- No declared version: CheckFailed
- Writer on an undeclared version: CheckFailed
- Same reader twice: CheckFailed
- Same writer twice: CheckFailed
- Shape without documents: CheckFailed
- Same field twice in a shape: CheckFailed
- Whole save without a sample: Review
- More shapes than documents: CheckFailed
- Unknown validation level: CheckFailed
- Only some documents scanned: Review
- Validation switched off: Block
- Stored order reversed: Pass
- Empty collection: Pass
- Driver and model agree on 22644 reads
