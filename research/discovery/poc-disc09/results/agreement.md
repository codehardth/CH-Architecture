# POC-DISC09 · Agreement between OPA and the CH resolver

[Experiment](../README.md) · [Faults](faults.md) · [Timing](benchmark.md)

Both engines returned the same complete report on all 4080 cases. 80 replay DISC06 observations and 4000 are generated with a fixed seed. A report includes every decision, matching rule, exception status and issue.

| Overall level | Cases |
|---|---:|
| Pass | 39 |
| Review | 1140 |
| Block | 2323 |
| CheckFailed | 578 |

| Decision code | Decisions |
|---|---:|
| AllowAnonymous | 431 |
| AmbiguousConvention | 159 |
| ApprovedException | 51 |
| AuthenticatedOnly | 5 |
| AuthenticationFinding | 520 |
| AuthenticationOnly | 460 |
| Configured | 631 |
| DeliveryFinding | 1126 |
| DeliveryObserved | 1239 |
| IncompleteEvidence | 721 |
| InvalidRoute | 533 |
| MissingInboxRow | 39 |
| NoPolicy | 517 |
| PathCaseDiffers | 94 |
| PermissionIsOptional | 36 |
| PermissionNotRequired | 128 |
| PermissionPresenceOnly | 3 |
| PermissionRequired | 58 |
| ProcessingConfirmed | 102 |
| ProcessingMismatch | 467 |
| RestrictionObserved | 12 |
| UnboundedMethod | 159 |
| UnknownProcessing | 728 |
| UnmodelledRequirement | 516 |
| UnresolvedEvidence | 484 |
| UnresolvedResource | 113 |
| UnverifiedInbox | 43 |
