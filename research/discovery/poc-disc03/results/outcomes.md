# POC-DISC03 · Fixture checks

[Experiment](../README.md) · [Input](../fixtures/realm.json) · [Inventory](inventory.json) · [DISC01 graph](graph.json)

All 29 expected outcomes matched. Review and CheckFailed rows use deliberate mutations.

| Case | Observed |
|---|---|
| Application inventory | Verified |
| Keycloak-only DISC01 graph | Verified |
| Same role name in realm and two clients | Verified |
| Disabled client and full-scope setting retained | Verified |
| Default and optional attachments | Verified |
| Composite role crosses namespaces | Verified |
| Role scope owner and target are distinct | Verified |
| Protocol mappers on both clients and scopes | Verified |
| Every source pointer resolves to the recorded value | Verified |
| Escaped JSON Pointers and client scopes | Verified |
| Order and generated IDs change only provenance | Verified |
| Ignored confidential fields cannot change either output | Verified |
| Token flag drift is visible outside the declaration graph | Verified |
| Missing mapping section | Review (IncompleteExport) |
| Unreported full-scope setting | Review (IncompleteClient) |
| Missing composite membership | Review (IncompleteExport) |
| Unresolved scope | Review (DanglingMapping) |
| Role from the wrong client | Review (DanglingMapping) |
| Client role without its owner | Review (UnknownRoleOwner) |
| Unresolved audience | Review (UnknownMapperClient) |
| Unsupported protocol mapper | Review (UnsupportedMapper) |
| Unsupported scope protocol | Review (UnsupportedProtocol) |
| Duplicate client ID | CheckFailed (DuplicateIdentity) |
| Duplicate role in one namespace | CheckFailed (DuplicateIdentity) |
| Repeated role mapping | CheckFailed (RepeatedMapping) |
| Duplicate mapper on one owner | CheckFailed (DuplicateMapper) |
| Scope both default and optional | CheckFailed (ConflictingScopes) |
| Cycle across a realm role and a client role | CheckFailed (CompositeCycle) |
| Checks leave their input unchanged | Verified |
