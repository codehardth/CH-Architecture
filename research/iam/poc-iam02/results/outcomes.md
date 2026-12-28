# POC-IAM02 · Endpoint authorization results

[Experiment](../README.md) · [Evidence](evidence.json) · [Optional rules](../conventions.example.yaml)

All 297 HTTP requests matched the fixture oracle. The table shows fallback enabled before the correction.
Both assessments use the same observations. A rule changes the report only. It never edits ASP.NET Core policies.

| Method and route | Without YAML | Expected permission | With conventions | Reader | Writer |
|---|---|---|---|---:|---:|
| `GET /api/info` | AuthenticatedOnly | info.read | Block (PermissionNotRequired) | 200 | 200 |
| `GET /api/invoices` | RestrictionObserved | invoices.read | Configured (PermissionRequired) | 403 | 403 |
| `GET /api/notes` | PermissionPresenceOnly | notes.read | Block (PermissionNotRequired) | 200 | 200 |
| `GET /api/orders` | RestrictionObserved | order.read | Configured (PermissionRequired) | 200 | 403 |
| `GET /api/orders/status` | AllowAnonymous | order.read | Configured (ReviewedAnonymous) | 200 | 200 |
| `GET /api/other` | UnmodelledRequirement | other.read | Review (UnmodelledRequirement) | 403 | 403 |
| `GET /api/reports` | AuthenticatedOnly | reports.read | Block (PermissionNotRequired) | 200 | 200 |
| `POST /api/invoices` | RestrictionObserved | invoices.write | Block (PermissionNotRequired) | 403 | 403 |
| `POST /api/orders` | RestrictionObserved | order.write | Block (PermissionIsOptional) | 200 | 200 |

Changing the requirement behind `order.write` changed the reader's POST from 200 to 403. The writer still received 200.

## Controls

| Test | Observed result |
|---|---|
| Anonymous override without approval | Block (AllowAnonymous) |
| Approval valid through its last day | Configured (ReviewedAnonymous) |
| Expired approval | Block (ExpiredException) |
| Different method cannot reuse approval | Block (AllowAnonymous) |
| Different path cannot reuse approval | Block (AllowAnonymous) |
| Approval cannot hide missing authorization | Block (NoPolicy) |
| Approval for a protected path | Review (ExceptionMismatch) |
| Unknown evidence remains unresolved | Review (UnresolvedEvidence) |
| Unmatched exception | Review |
| No implicit plural conversion | Block (PermissionNotRequired) |
| Unknown verb | Review (NoConventionMatch) |
| Parameterized resource | Review (NoConventionMatch) |
| Prefix segment boundary | Review (NoConventionMatch) |
| Authentication block takes precedence | Block (AuthenticationFinding) |
| Missing policy stays a failure | CheckFailed (AuthenticationFinding) |
| Single-value clause alongside alternatives | Configured (PermissionRequired) |
| Two broader clauses can accept different values | Block (PermissionIsOptional) |
| Permission value case differs | Block (PermissionNotRequired) |
| Right permission without an identity requirement | Review (IdentityUnconfirmed) |
| Wrong permission without an identity requirement | Block (PermissionNotRequired) |
| Unknown finding from IAM01 | Review (UnresolvedEvidence) |
| Base path at the root | Configured (PermissionRequired) |
| Unknown field | Rejected |
| Duplicate convention | Rejected |
| YAML alias | Rejected |
| Invalid template | Rejected |
| Unbounded exception | Rejected |
| Exception for other access | Rejected |
| Base path with a trailing slash | Rejected |
| Missing owner | Rejected |
| Missing reason | Rejected |
| Invalid expiry date | Rejected |
| Duplicate exception | Rejected |
| Second document | Rejected |
| Typed custom handler | Review |
| Typed role handler | Review |
| Framework default for signing key validation | Broad write policy: Block. Correct read policy: Review (AuthenticationReview) |
| Claims transformation | Broad write policy: Block. Correct read policy: Review (AuthenticationReview) |
| Handler for an application requirement | Broad write policy: Block. Correct read policy: Configured (PermissionRequired) |
| Claim type in another case | Broad write policy: Block. Correct read policy: Configured (PermissionRequired) |
| Empty app | Review |
| Same method and template across hosts | Both retained for review |
