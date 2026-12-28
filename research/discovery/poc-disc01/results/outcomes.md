# POC-DISC01 · Observed results

[Experiment](../README.md) · [Example graph](graph.json) · [Full report](evidence.json)

Every row reproduced the original publications, bindings and receipts as well as the MQ06
verdict, findings, service edges and cycle groups. Discovery quality describes the evidence
available to a checker. MQ06 independently evaluates that evidence against its contracts.

| MQ06 case | Publications | Bindings | Receipts | Entities | Relations | Discovery | MQ06 |
|---|---:|---:|---:|---:|---:|---|---|
| one owner | 1 | 1 | 1 | 24 | 26 | Complete | Pass |
| approved fan-out | 1 | 2 | 2 | 27 | 30 | Complete | Pass |
| repeat publisher | 2 | 1 | 2 | 26 | 32 | Complete | Pass |
| acyclic chain | 2 | 2 | 2 | 31 | 33 | Complete | Pass |
| hash matches zero or many words | 2 | 1 | 2 | 28 | 32 | Complete | Pass |
| overlapping bindings, one queue | 1 | 2 | 1 | 25 | 27 | Complete | Pass |
| star stops at one word | 2 | 2 | 2 | 31 | 33 | Complete | Pass |
| wrong owner | 1 | 1 | 1 | 25 | 26 | Complete | Block |
| two publishers | 2 | 1 | 2 | 27 | 32 | Complete | Block |
| undeclared event | 2 | 1 | 2 | 28 | 32 | Complete | Block |
| wrong key still delivered | 1 | 1 | 1 | 24 | 26 | Complete | Block |
| missing business route | 1 | 0 | 0 | 20 | 22 | Review | Block |
| unapproved fan-out | 1 | 2 | 2 | 28 | 30 | Complete | Block |
| approved patterns leak a second event | 2 | 2 | 3 | 32 | 36 | Complete | Block |
| unused extra binding | 1 | 2 | 1 | 26 | 27 | Complete | Block |
| broader pattern, same receipt | 1 | 1 | 1 | 24 | 26 | Complete | Block |
| queue without a consumer | 1 | 1 | 1 | 23 | 26 | Complete | Block |
| wrong service on the approved queue | 1 | 1 | 1 | 24 | 26 | Complete | Block |
| owner not exercised | 1 | 2 | 1 | 26 | 27 | Complete | Review |
| self subscription | 1 | 1 | 1 | 23 | 26 | Complete | Review |
| three-service cycle with downstream reader | 3 | 4 | 4 | 40 | 44 | Complete | Review |
| unapproved return route closes a cycle | 2 | 3 | 3 | 34 | 37 | Complete | Block |
| approved pattern leaks an unsent event | 1 | 2 | 1 | 26 | 27 | Complete | Block |

## Model and input checks

| Case | Quality | Observed outcome |
|---|---|---|
| HTTP method in identity | Complete | GET and POST retain distinct handlers |
| Group and endpoint metadata | Complete | Both named policies and shared resource preserved |
| Anonymous override | Complete | Both observations retained |
| Default policy and missing metadata | Complete | Unnamed policy and absent metadata stay distinct |
| Client role scope | Complete | Only the orders client role is assigned |
| Policy and role with the same name | Complete | No inferred grant |
| Shared service | Complete | Both service origins preserved |
| One graph with two owner rules | Complete | Changing only the contract changed Pass to Block |
| Structural identity with delimiters | Complete | Scope and name remain separate |
| Only inferred handler | Review | InferredOnly |
| Observed handler corroborates inference | Complete | No issues |
| Two handlers for one endpoint | Review | AmbiguousTarget |
| Missing handler mapping | Review | MissingRelation |
| Endpoint without authorization evidence | Review | UnknownAuthorization |
| Conflicting authorization evidence | Review | ConflictingAuthorization |
| Dangling role assignment | Review | UnknownTarget |
| Dangling principal | Review | UnknownSubject |
| Missing receiver status | Review | UnknownDelivery |
| Contradictory receipt | Review | ConflictingDelivery |
| Partial application inventory | Review | Partial |
| Empty realm inventory | Review | EmptySource |
| Unavailable realm | Review | Unavailable |
| Missing provider | Review | MissingSource |
| Application with one expected provider | Complete | No issues |
| Provider outside the expected list | Review | UnexpectedSource |
| Handler reported by RabbitMQ | CheckFailed | ProviderMismatch |
| Unattributed provider | CheckFailed | MissingSource |
| Unavailable provider emits facts | CheckFailed | UnavailableWithFacts |
| Duplicate source report | CheckFailed | DuplicateSource |
| Endpoint assigned a role directly | CheckFailed | InvalidShape |
| Malformed input with incomplete coverage | CheckFailed | InvalidShape, Partial |
| Preserve both confidence levels | Complete | Two observations of one relation |
| Unknown schema version | CheckFailed | Rejected input |
| Empty scope | CheckFailed | Rejected input |
| Missing locator | CheckFailed | Rejected input |
| Unsafe source path | CheckFailed | Rejected input |
| Malformed JSON pointer | CheckFailed | Rejected input |
| Empty provider list | CheckFailed | Rejected input |
| Role location under another client | CheckFailed | Rejected input |
| Handler location on another route | CheckFailed | Rejected input |
| Repeated receipt on one queue | CheckFailed | Rejected input |
| Unexpected policy payload | CheckFailed | Rejected input |
| Duplicate JSON property | CheckFailed | Rejected input |
| Unknown relation | CheckFailed | Rejected input |
| Numeric confidence | CheckFailed | Rejected input |
| Unexpected client secret | CheckFailed | Rejected input |
