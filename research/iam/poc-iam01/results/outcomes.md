# POC-IAM01 · Zero-configuration authentication results

[Experiment](../README.md) · [Full observations](evidence.json) · [Sample app](../Sample.cs)

All 132 statuses matched the fixture expectations. Configured describes the registered options. Each status comes from a separate request through the middleware.

| Fallback | Route | Source | Selected scheme | Assessment | None | Orders | Billing | No staff claim |
|---|---|---|---|---|---:|---:|---:|---:|
| Off | `GET /audit` | Explicit | RealmJwt | Configured | 401 | 200 | 401 | 403 |
| Off | `GET /billing` | Explicit | BillingJwt | Configured | 401 | 401 | 200 | 401 |
| Off | `GET /info` | None | — | Review (NoPolicy) | 200 | 200 | 200 | 200 |
| Off | `GET /orders/list` | Default | RealmJwt | Configured | 401 | 200 | 401 | 200 |
| Off | `GET /orders/status` | Default | RealmJwt | Review (AllowAnonymous) | 200 | 200 | 200 | 200 |
| Off | `GET /profile` | Default | RealmJwt | Configured | 401 | 200 | 401 | 200 |
| On | `GET /audit` | Explicit | RealmJwt | Configured | 401 | 200 | 401 | 403 |
| On | `GET /billing` | Explicit | BillingJwt | Configured | 401 | 401 | 200 | 401 |
| On | `GET /info` | Fallback | RealmJwt | Configured | 401 | 200 | 401 | 200 |
| On | `GET /orders/list` | Default | RealmJwt | Configured | 401 | 200 | 401 | 200 |
| On | `GET /orders/status` | Default | RealmJwt | Review (AllowAnonymous) | 200 | 200 | 200 | 200 |
| On | `GET /profile` | Default | RealmJwt | Configured | 401 | 200 | 401 | 200 |

Every protected route returned 401 for the other issuer, unrelated audience, missing audience, missing expiry, expired token, future validity window and untrusted signing key. The raw status matrix includes these seven cases.

## Additional checks

| Case | Result | Evidence |
|---|---|---|
| Core SignedTokenNotRequired | Block | SignedTokenNotRequired |
| Core SigningKeyValidationOff | Review | SigningKeyValidationOff |
| Core KeySourceUnknown | Review | KeySourceUnknown |
| Core IssuerValidationOff | Block | IssuerValidationOff |
| Core IssuerUnknown | Review | IssuerUnknown |
| Core AudienceValidationOff | Block | AudienceValidationOff |
| Core AudienceNotRequired | Block | AudienceNotRequired |
| Core AudienceUnknown | Review | AudienceUnknown |
| Core LifetimeValidationOff | Block | LifetimeValidationOff |
| Core ExpirationNotRequired | Block | ExpirationNotRequired |
| Core LongClockSkew | Review | LongClockSkew |
| Core InsecureMetadata | Block | InsecureMetadata |
| Core CustomMetadataClient | Review | CustomMetadataClient |
| Block takes precedence over review | Block | IssuerValidationOff |
| Unresolvable authentication scheme | Review | NoAuthenticateScheme |
| No endpoints mapped | Review | EmptyInventory |
| Named policy missing | CheckFailed | MissingPolicy |
| Explicit scheme missing | CheckFailed | MissingScheme |
| Policy selects two schemes | Review | MultipleSchemes |
| JWT handler without audience | Review | AudienceUnknown |
| Cookie handler | Review | UnverifiedHandler |
| Forwarded handler | Review | ForwardedScheme |
| JWT event callback | Review | CustomValidation |
| Manager reads metadata over HTTP | Block | InsecureMetadata |
| Claims without explicit identity requirement | Review | NoExplicitIdentityRequirement |
| Inline policy | Review | UnresolvedPolicy |
| Authenticate differs from challenge | Configured | api |
| Authority without metadata download | Configured | metadata |
| Handler that approves every requirement | Review | BroadAuthorizationHandler, 200 without a token |
| Typed handler that overrides the entry point | Review | BroadAuthorizationHandler, 200 without a token |
| Handler typed to any requirement | Review | BroadAuthorizationHandler, 200 without a token |
| Handler for one application requirement | Configured | No findings, 401 without a token |
| Replaced policy evaluator | Review | ReplacedSecurityService, 200 without a token |
| Replaced authorization service | Review | ReplacedSecurityService, 200 without a token |
| Replaced authorization result handler | Review | ReplacedSecurityService, 200 without a token |
| Replaced authentication service | Review | ReplacedSecurityService, 200 without a token |
| Replaced scheme provider | Review | ReplacedSecurityService, 401 without a token |
| Security service that cannot be created | Review | UnresolvedSecurityService |
| Lambda handler | Configured | No findings, 401 without a token |
| Health check without a handler method | Configured | No findings, 401 without a token |
| Route open to every method | Configured | No findings, 401 without a token |
| Custom algorithm check | Review | CustomValidation, 401 without a token |
| Custom token type check | Review | CustomValidation, 401 without a token |
| Custom replay check | Review | CustomValidation, 401 without a token |
| Options that throw an unexpected exception | CheckFailed | InvalidOptions |
| Metadata client that accepts any certificate | Review | CustomMetadataClient |
| Own metadata manager over HTTPS | Review | CustomMetadataClient |
