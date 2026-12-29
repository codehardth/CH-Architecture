# POC-DB04 · Redis key ownership results

[Experiment](../README.md) · [Declaration](../fixtures/declared.json) · [Evidence](evidence.json)

Verified 35 deployments on Redis 8.12.2. Pass 4, Block 26, Review 5. 24 controls.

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
| 8 | category restores a command | Block | KeylessWrite, KeyNamesVisible | orders ran FLUSHDB, keys left 0 |
| 9 | server functions left writable | Block | KeylessWrite | orders ran FUNCTION FLUSH |
| 10 | account can change its own rules | Block | AdministrativeCommand | orders read amount=900 after granting itself ~* |
| 11 | selector adds a write category | Block | ForeignWrite | orders replaced catalog:price:1 |
| 12 | key names listed | Review | KeyNamesVisible | orders listed billing:invoice:1, value denied |
| 13 | default account left open | Block | UndeclaredAccount | anonymous read amount=900 |
| 14 | misspelled prefix | Block | ForeignRead, ForeignWrite, OwnerReadDenied, OwnerWriteDenied | denied |
| 15 | missing account | Block | MissingAccount | sign-in refused |
| 16 | account without a password | Block | NoPassword | any password read amount=900 |
| 17 | declared reader without a grant | Block | ReaderDenied | denied |
| 18 | pattern outside the model | Review | UnsupportedRule | orders replaced catalog:price:1 |
| 19 | sliding entry shared for reading | Block | SlidingRefreshDenied | denied |
| 20 | sliding entry with a refresh grant | Pass | — | orders read page |
| 21 | refresh grant without PEXPIRE | Block | SlidingRefreshDenied | denied |
| 22 | write without expiry | Block | MissingExpiry | expiry none |
| 23 | overwrite drops expiry | Block | MissingExpiry | expiry none |
| 24 | overwrite keeps expiry | Pass | — | expiry 1800 |
| 25 | counter recreated after expiry | Block | MissingExpiry | expiry none |
| 26 | expiry above the limit | Block | ExpiryTooLong | expiry 86400 |
| 27 | durable counter expires | Block | UnexpectedExpiry | next number 1 after 1000 |
| 28 | only the fields expire | Review | FieldExpiryOnly | expiry none |
| 29 | string where the reader expects a cache entry | Block | TypeMismatch | WRONGTYPE |
| 30 | field names change case | Block | FieldMismatch | orders read Amount=0 Currency=null |
| 31 | binary replaces JSON | Block | FormatMismatch | JsonException |
| 32 | cache without its prefix, narrow grant | Pass | — | denied |
| 33 | cache without its prefix, all keys | Block | ForeignRead, ForeignWrite, UnownedKey | expiry 1200 |
| 34 | undeclared family | Review | UndeclaredFamily | expiry none |
| 35 | second database | Review | UnscannedDatabase | orders read Amount=1 from db1 |

## Checker controls

- No declared service: CheckFailed
- One prefix inside another: CheckFailed
- Prefix without a separator: CheckFailed
- Family outside its owner: CheckFailed
- Unknown reader: CheckFailed
- Snapshot without accounts: CheckFailed
- Snapshot without command categories: CheckFailed
- Same key twice: CheckFailed
- Service that is also an operator: CheckFailed
- Snapshot without administrative commands: CheckFailed
- Operator without a password: Block
- Every administrative command: Block
- Old name for replication: Block
- Key names listed by a newer command: Review
- One harmless subcommand: Pass
- Command from a module: Review
- Category from a module: Review
- Unsupported rule beside a foreign key: Block
- Owner cannot refresh its sliding entry: Block
- One field of a durable hash expires: Block
- Limit between two rounded values: Pass
- Declared fields in another order: Pass
- Entry order reversed: Pass
- A violation and a review together: Block
