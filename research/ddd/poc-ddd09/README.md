# POC-DDD09 · Value object semantics

[Controls](Values.cs) · [Invalid consumer](InvalidUse.cs) · [Run Phase 4](../../fcis/poc-14g/README.md#run-phase-4) · [Evidence](../../fcis/poc-14g/results/evidence.json)

The API uses a handwritten ID and the import path uses a Vogen 8.0.5 ID. Both factories reject -1 and 0 and round-trip 1 and 41. Two independently constructed 41s compare equal and have the same hash. Adding both and 42 to a set yields two keys. Different values can share a hash.

| Evidence source | Observation |
|---|---|
| Generated implementation | The locked generator emits the typed ID. Its factory, equality and hashing pass the same runtime checks as the handwritten type. |
| Consumer compilation | A separate build with `InvalidUse=true` must report VOG009 at the explicit default construction in InvalidUse.cs. |
| Consumer runtime | Reading the value of a zero-initialized array element raises the validation exception. |
| Collection ownership | Before mutation three equal objects share one key. Changing an inner element through the original array changes equality and hash for the shallow wrapper. A deep copy retains both. |

The invalid construction belongs to the consumer. This sample measures one generator version and one underlying type. Generated sources stay under obj.
