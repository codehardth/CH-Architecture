# IAM09 · Effective permission changes

[Method](../README.md) · [Validated grants](grants.json) · [Decisions](evidence.json)

| Change | From | To | Added | Removed | Excess | Missing | Verdict |
|---|---|---|---:|---:|---:|---:|---|
| Direct grant | read | both | 1 | 0 | 1 | 0 | Block |
| Client composite | read | editor | 1 | 0 | 1 | 0 | Block |
| Realm composite | read | supervisor | 1 | 0 | 1 | 0 | Block |
| Group membership | read | group | 1 | 0 | 1 | 0 | Block |
| Scope widened | narrow | editor | 1 | 0 | 1 | 0 | Block |
| Constant mapper | read | constant | 1 | 1 | 1 | 1 | Block |
| Mapper disabled | write | disabled | 0 | 1 | 0 | 1 | Review |
| Nested grant restored | nested | read | 1 | 0 | 0 | 0 | Pass |
| Same-name billing role | read | billing-only | 0 | 1 | 0 | 1 | Review |
| Excess persists | both | group | 0 | 0 | 1 | 0 | Block |
| Excess revoked | group | read | 0 | 1 | 0 | 0 | Pass |
| Same grants | read | narrow | 0 | 0 | 0 | 0 | Pass |
| Wrong audience | read | wrong-audience | 0 | 1 | 0 | 1 | Review |
| No token evidence | both | unavailable | 0 | 0 | 0 | 0 | Review |
| Unknown baseline | unavailable | both | 0 | 0 | 1 | 0 | Block |
| Inclusive approval | read | group | 1 | 0 | 0 | 0 | Accepted |
| Expired without a diff | both | both | 0 | 0 | 1 | 0 | Block |
| Future approval | read | both | 1 | 0 | 1 | 0 | Block |
| Other audience | read | both | 1 | 0 | 1 | 0 | Block |
| Other principal | read | both | 1 | 0 | 1 | 0 | Block |
| No approver | read | both | 1 | 0 | 0 | 0 | CheckFailed |
