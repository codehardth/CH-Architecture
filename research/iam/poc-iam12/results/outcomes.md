# IAM12 · Provider equivalence

[Method](../README.md) · [Evidence](evidence.json)

| Case | Keycloak | OpenIddict | Result |
|---|---|---|---|
| signed/read | 403 Permission | 403 Permission | Equivalent |
| signed/write | 403 Permission | 403 Permission | Equivalent |
| reader/read | 200 Allow | 200 Allow | Equivalent |
| reader/write | 403 Permission | 403 Permission | Equivalent |
| writer/read | 403 Permission | 403 Permission | Equivalent |
| writer/write | 200 Allow | 200 Allow | Equivalent |
| approver/read | 403 Permission | 403 Permission | Equivalent |
| approver/write | 403 Permission | 403 Permission | Equivalent |
| south/read | 403 Permission | 403 Permission | Equivalent |
| south/write | 403 Permission | 403 Permission | Equivalent |
| missing/read | 403 Permission | 403 Permission | Equivalent |
| missing/write | 403 Permission | 403 Permission | Equivalent |
| invalid/read | 403 Permission | 403 Permission | Equivalent |
| invalid/write | 403 Permission | 403 Permission | Equivalent |
| other/read | 401 Challenge | 401 Challenge | Equivalent |
| other/write | 401 Challenge | 401 Challenge | Equivalent |
| alias/read | 403 Permission | 403 Permission | Equivalent |
| alias/write | 403 Permission | 403 Permission | Equivalent |
| absent/read | 401 Challenge | 401 Challenge | Equivalent |
| absent/write | 401 Challenge | 401 Challenge | Equivalent |
| approve/exact-limit | 200 Allow | 200 Allow | Equivalent |
| approve/last-open-hour | 200 Allow | 200 Allow | Equivalent |
| approve/over-limit | 403 Amount | 403 Amount | Equivalent |
| approve/zero | 403 Amount | 403 Amount | Equivalent |
| approve/negative | 403 Amount | 403 Amount | Equivalent |
| approve/different-currency | 403 Currency | 403 Currency | Equivalent |
| approve/owner | 403 SelfApproval | 403 SelfApproval | Equivalent |
| approve/other-tenant | 403 Tenant | 403 Tenant | Equivalent |
| approve/other-department | 403 Department | 403 Department | Equivalent |
| approve/completed | 403 State | 403 State | Equivalent |
| approve/too-early | 403 Window | 403 Window | Equivalent |
| approve/closing-time | 403 Window | 403 Window | Equivalent |
| approve/freeze | 403 Window | 403 Window | Equivalent |
| approve/unknown-time | 403 MissingEnvironment | 403 MissingEnvironment | Equivalent |
| approve/unknown-freeze | 403 MissingEnvironment | 403 MissingEnvironment | Equivalent |
| approve/no-department | 403 MissingSubject | 403 MissingSubject | Equivalent |
| approve/malformed-limit | 403 MissingSubject | 403 MissingSubject | Equivalent |
| approve/missing-owner | 403 MissingResource | 403 MissingResource | Equivalent |
| approve/missing-amount | 403 MissingResource | 403 MissingResource | Equivalent |
| approve/missing-tenant | 403 MissingResource | 403 MissingResource | Equivalent |
| approve/no-grant | 403 Permission | 403 Permission | Equivalent |
| unsupported department | 200 Allow | 403 MissingSubject | Review |
| extra write scope | 403 Permission | 200 Allow | Excess |
