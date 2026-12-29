# IAM11 · Invoice approval

[Method](../README.md) · [Evidence](evidence.json)

| Scenario | Caller | HTTP | Reason | Calls |
|---|---|---|---|---|
| exact-limit | approver | 200 | Allow | 1 |
| last-open-hour | approver | 200 | Allow | 1 |
| over-limit | approver | 403 | Amount | 0 |
| zero | approver | 403 | Amount | 0 |
| negative | approver | 403 | Amount | 0 |
| different-currency | approver | 403 | Currency | 0 |
| owner | approver | 403 | SelfApproval | 0 |
| other-tenant | south | 403 | Tenant | 0 |
| other-department | approver | 403 | Department | 0 |
| completed | approver | 403 | State | 0 |
| too-early | approver | 403 | Window | 0 |
| closing-time | approver | 403 | Window | 0 |
| freeze | approver | 403 | Window | 0 |
| unknown-time | approver | 403 | MissingEnvironment | 0 |
| unknown-freeze | approver | 403 | MissingEnvironment | 0 |
| no-department | missing | 403 | MissingSubject | 0 |
| malformed-limit | invalid | 403 | MissingSubject | 0 |
| missing-owner | approver | 403 | MissingResource | 0 |
| missing-amount | approver | 403 | MissingResource | 0 |
| missing-tenant | approver | 403 | MissingResource | 0 |
| no-grant | writer | 403 | Permission | 0 |
