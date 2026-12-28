# POC-DISC03 · Fixture checks

[Experiment](../README.md) · [Input](../fixtures/realm.json) · [Inventory](inventory.json) · [DISC01 graph](graph.json)

All 53 expected outcomes matched. Review and CheckFailed rows use deliberate mutations.

| Case | Observed |
|---|---|
| Application inventory | Verified |
| Keycloak-only DISC01 graph | Verified |
| Same role name in realm and two clients | Verified |
| Disabled client and full-scope setting retained | Verified |
| Default and optional attachments | Verified |
| Composite role crosses namespaces | Verified |
| Default role and its members | Verified |
| Role scope owner and target are distinct | Verified |
| Protocol mappers on both clients and scopes | Verified |
| Every source pointer resolves to the recorded value | Verified |
| Escaped JSON Pointers and client scopes | Verified |
| Order and generated IDs change only provenance | Verified |
| Ignored confidential fields cannot change either output | Verified |
| Client role prefix is recorded | Verified |
| Realm role prefix is recorded | Verified |
| User info setting is recorded | Verified |
| Introspection setting is recorded | Verified |
| Lightweight token setting is recorded | Verified |
| Claim JSON type is recorded | Verified |
| A slash in the realm name cannot imitate a client scope | Verified |
| Token flag drift is visible outside the declaration graph | Verified |
| Missing mapping section | Review (IncompleteExport) |
| Unreported client setting `fullScopeAllowed` | Review (IncompleteClient) |
| Unreported client setting `enabled` | Review (IncompleteClient) |
| Unreported client setting `publicClient` | Review (IncompleteClient) |
| Unreported realm state | Review (IncompleteExport) |
| Missing scope attachments on two clients | Review (IncompleteExport) |
| Role mapping without roles | Review (IncompleteExport) |
| Missing default role | Review (IncompleteExport) |
| Unresolved default role | Review (UnknownDefaultRole) |
| Empty realm | Review (EmptyInventory) |
| Missing composite membership | Review (IncompleteExport) |
| Unresolved scope | Review (DanglingMapping) |
| Role from the wrong client | Review (DanglingMapping) |
| Client role without its owner | Review (UnknownRoleOwner) |
| Unresolved audience | Review (UnknownMapperClient) |
| Unsupported protocol mapper | Review (UnsupportedMapper) |
| Role mapper without `id.token.claim` | Review (UnsupportedMapper) |
| Role mapper without `access.token.claim` | Review (UnsupportedMapper) |
| Role mapper without `multivalued` | Review (UnsupportedMapper) |
| Role mapper without `claim.name` | Review (UnsupportedMapper) |
| Unknown mapper setting | Review (UnknownMapperSetting) |
| Mapper without a protocol | Review (IncompleteExport) |
| SAML mapper | Review (UnsupportedMapperProtocol) |
| A SAML mapper is not reported as missing data | Verified |
| Unsupported scope protocol | Review (UnsupportedProtocol) |
| Duplicate client ID | CheckFailed (DuplicateIdentity) |
| Duplicate role in one namespace | CheckFailed (DuplicateIdentity) |
| Repeated role mapping | CheckFailed (RepeatedMapping) |
| Duplicate mapper on one owner | CheckFailed (DuplicateMapper) |
| Scope both default and optional | CheckFailed (ConflictingScopes) |
| Cycle across a realm role and a client role | Review (CompositeCycle) |
| Checks leave their input unchanged | Verified |
