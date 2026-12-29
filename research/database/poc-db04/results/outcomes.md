# POC-DB04 · Redis key ownership results

[Experiment](../README.md) · [Declaration](../fixtures/declared.json) · [Evidence](evidence.json)

Verified 28 deployments on Redis 8.12.2. Pass 4, Block 19, Review 5. 10 controls.

The last column is what a client saw after the snapshot, not a prediction. Each case expects exact findings and one exact outcome.

| # | Deployment | Verdict | Findings | Observed with a real client |
|---|---|---|---|---|
| 1 | baseline | Pass | — | orders read Amount=42.5 Currency=THB |
| 2 | all keys | Block | ForeignRead, ForeignWrite | orders replaced catalog:price:1 |
| 3 | prefix without its separator | Block | ForeignRead, ForeignWrite | orders wrote orders-archive:1 |
| 4 | shared prefix granted for writes | Block | ForeignWrite | orders replaced catalog:price:1 |
| 5 | undeclared reader | Block | ForeignRead | orders read amount=900 |
| 6 | selector adds a write | Block | ForeignWrite | orders replaced catalog:price:1 |
| 7 | command without a key | Block | KeylessWrite | orders ran FLUSHDB, keys left 0 |
| 8 | key names listed | Review | KeyNamesVisible | orders listed billing:invoice:1, value denied |
| 9 | default account left open | Block | UndeclaredAccount | anonymous read amount=900 |
| 10 | misspelled prefix | Block | ForeignRead, ForeignWrite, OwnerReadDenied, OwnerWriteDenied | denied |
| 11 | missing account | Block | MissingAccount | sign-in refused |
| 12 | pattern outside the model | Review | UnsupportedRule | orders replaced catalog:price:1 |
| 13 | sliding entry shared for reading | Block | SlidingRefreshDenied | denied |
| 14 | sliding entry with a refresh grant | Pass | — | orders read page |
| 15 | write without expiry | Block | MissingExpiry | expiry none |
| 16 | overwrite drops expiry | Block | MissingExpiry | expiry none |
| 17 | overwrite keeps expiry | Pass | — | expiry 1800 |
| 18 | counter recreated after expiry | Block | MissingExpiry | expiry none |
| 19 | expiry above the limit | Block | ExpiryTooLong | expiry 86400 |
| 20 | durable counter expires | Block | UnexpectedExpiry | next number 1 after 1000 |
| 21 | only the fields expire | Review | FieldExpiryOnly | expiry none |
| 22 | string where the reader expects a cache entry | Block | TypeMismatch | WRONGTYPE |
| 23 | field names change case | Block | FieldMismatch | orders read Amount=0 Currency=null |
| 24 | binary replaces JSON | Block | FormatMismatch | JsonException |
| 25 | cache without its prefix, narrow grant | Pass | — | denied |
| 26 | cache without its prefix, all keys | Block | ForeignRead, ForeignWrite, UnownedKey | expiry 1200 |
| 27 | undeclared family | Review | UndeclaredFamily | expiry none |
| 28 | second database | Review | UnscannedDatabase | orders read Amount=1 from db1 |

## Checker controls

- No declared service: CheckFailed
- One prefix inside another: CheckFailed
- Prefix without a separator: CheckFailed
- Family outside its owner: CheckFailed
- Unknown reader: CheckFailed
- Snapshot without accounts: CheckFailed
- Snapshot without command categories: CheckFailed
- Same key twice: CheckFailed
- Entry order reversed: Pass
- A violation and a review together: Block
