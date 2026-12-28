# POC-MQ01 · Messaging boundaries

[Method](../README.md) · [Cases](../cases.yaml) · [Diagnostics](evidence.json)

147 matched probes. Allowing direct SDK use in Shell changed 39 blocks to passes. All other findings were identical.

| Language | Block | Review | Pass |
|---|---:|---:|---:|
| dotnet | 39 | 7 | 24 |
| typescript | 45 | 8 | 24 |

## Decisions

Each row is a source and layer pair. A block takes precedence over review.

| Probe | Layer | Default | Rules | Allow Shell SDK |
|---|---|---|---|---|
| dotnet/rabbit-publish | Core | block | MQ001, MQ002 | block |
| dotnet/rabbit-publish | Shell | block | MQ003 | pass |
| dotnet/rabbit-publish | Infrastructure | pass | — | pass |
| dotnet/rabbit-consume | Core | block | MQ001, MQ002 | block |
| dotnet/rabbit-consume | Shell | block | MQ003 | pass |
| dotnet/rabbit-consume | Infrastructure | pass | — | pass |
| dotnet/rabbit-ack | Core | block | MQ001, MQ002 | block |
| dotnet/rabbit-ack | Shell | block | MQ003 | pass |
| dotnet/rabbit-ack | Infrastructure | pass | — | pass |
| dotnet/rabbit-property | Core | block | MQ001, MQ002 | block |
| dotnet/kafka-produce | Core | block | MQ001, MQ002 | block |
| dotnet/kafka-produce | Shell | block | MQ003 | pass |
| dotnet/kafka-produce | Infrastructure | pass | — | pass |
| dotnet/kafka-subscribe | Core | block | MQ001, MQ002 | block |
| dotnet/kafka-subscribe | Shell | block | MQ003 | pass |
| dotnet/kafka-subscribe | Infrastructure | pass | — | pass |
| dotnet/nats-publish | Core | block | MQ001, MQ002 | block |
| dotnet/nats-publish | Shell | block | MQ003 | pass |
| dotnet/nats-publish | Infrastructure | pass | — | pass |
| dotnet/nats-subscribe | Core | block | MQ001, MQ002 | block |
| dotnet/nats-subscribe | Shell | block | MQ003 | pass |
| dotnet/nats-subscribe | Infrastructure | pass | — | pass |
| dotnet/servicebus-send | Core | block | MQ001, MQ002 | block |
| dotnet/servicebus-send | Shell | block | MQ003 | pass |
| dotnet/servicebus-send | Infrastructure | pass | — | pass |
| dotnet/servicebus-new | Core | block | MQ001, MQ002 | block |
| dotnet/servicebus-new | Shell | block | MQ003 | pass |
| dotnet/servicebus-new | Infrastructure | pass | — | pass |
| dotnet/sqs-receive | Core | block | MQ001, MQ002 | block |
| dotnet/sqs-receive | Shell | block | MQ003 | pass |
| dotnet/sqs-receive | Infrastructure | pass | — | pass |
| dotnet/mass-publish | Core | block | MQ001, MQ002 | block |
| dotnet/mass-publish | Shell | block | MQ003 | pass |
| dotnet/mass-publish | Infrastructure | pass | — | pass |
| dotnet/mass-contract | Core | block | MQ002 | block |
| dotnet/mass-contract | Shell | block | MQ003 | pass |
| dotnet/mass-contract | Infrastructure | pass | — | pass |
| dotnet/rabbit-type-alias | Core | block | MQ002 | block |
| dotnet/rabbit-type-alias | Shell | block | MQ003 | pass |
| dotnet/rabbit-type-alias | Infrastructure | pass | — | pass |
| dotnet/adapter | Core | block | MQ002 | block |
| dotnet/adapter | Shell | pass | — | pass |
| dotnet/adapter-leak | Core | block | MQ001, MQ002 | block |
| dotnet/adapter-leak | Shell | block | MQ003 | pass |
| dotnet/adapter-object | Core | block | MQ002 | block |
| dotnet/adapter-object | Shell | block | MQ003 | pass |
| dotnet/shell-orchestration | Shell | pass | — | pass |
| dotnet/port | Core | review | MQ001U | review |
| dotnet/port | Shell | pass | — | pass |
| dotnet/delegate | Core | review | MQ001U | review |
| dotnet/dynamic | Core | review | MQ001U | review |
| dotnet/mixed | Core | block | MQ001, MQ001U, MQ002 | block |
| dotnet/data | Core | pass | — | pass |
| dotnet/same-name | Core | pass | — | pass |
| dotnet/method-group | Core | block | MQ002 | block |
| dotnet/name-only | Core | block | MQ002 | block |
| dotnet/private-helper | Core | block | MQ001, MQ002 | block |
| dotnet/virtual | Core | review | MQ001U | review |
| dotnet/event-attribute | Core | block | MQ002 | block |
| dotnet/event-attribute | Shell | block | MQ003 | pass |
| dotnet/event-attribute | Infrastructure | pass | — | pass |
| dotnet/qualified-attribute | Core | block | MQ002 | block |
| dotnet/local-attribute | Core | pass | — | pass |
| dotnet/port-callback | Core | review | MQ001U | review |
| dotnet/port-callback | Shell | pass | — | pass |
| dotnet/delegate-callback | Core | review | MQ001U | review |
| dotnet/known-callback | Core | pass | — | pass |
| dotnet/standard-library | Core | pass | — | pass |
| dotnet/observer | Core | review | MQ001U | review |
| dotnet/returned-callback | Core | pass | — | pass |
| typescript/rabbit-publish | Core | block | MQ001, MQ002 | block |
| typescript/rabbit-publish | Shell | block | MQ003 | pass |
| typescript/rabbit-publish | Infrastructure | pass | — | pass |
| typescript/rabbit-consume | Core | block | MQ001, MQ002 | block |
| typescript/rabbit-consume | Shell | block | MQ003 | pass |
| typescript/rabbit-consume | Infrastructure | pass | — | pass |
| typescript/rabbit-connect | Core | block | MQ001, MQ002 | block |
| typescript/rabbit-connect | Shell | block | MQ003 | pass |
| typescript/rabbit-connect | Infrastructure | pass | — | pass |
| typescript/kafka-produce | Core | block | MQ001, MQ002 | block |
| typescript/kafka-produce | Shell | block | MQ003 | pass |
| typescript/kafka-produce | Infrastructure | pass | — | pass |
| typescript/kafka-subscribe | Core | block | MQ001, MQ002 | block |
| typescript/kafka-subscribe | Shell | block | MQ003 | pass |
| typescript/kafka-subscribe | Infrastructure | pass | — | pass |
| typescript/kafka-new | Core | block | MQ001, MQ002 | block |
| typescript/kafka-new | Shell | block | MQ003 | pass |
| typescript/kafka-new | Infrastructure | pass | — | pass |
| typescript/nats-publish | Core | block | MQ001, MQ002 | block |
| typescript/nats-publish | Shell | block | MQ003 | pass |
| typescript/nats-publish | Infrastructure | pass | — | pass |
| typescript/nats-subscribe | Core | block | MQ001, MQ002 | block |
| typescript/nats-subscribe | Shell | block | MQ003 | pass |
| typescript/nats-subscribe | Infrastructure | pass | — | pass |
| typescript/rabbit-callback | Core | block | MQ002 | block |
| typescript/rabbit-callback | Shell | block | MQ003 | pass |
| typescript/rabbit-callback | Infrastructure | pass | — | pass |
| typescript/kafka-type | Core | block | MQ002 | block |
| typescript/kafka-type | Shell | block | MQ003 | pass |
| typescript/kafka-type | Infrastructure | pass | — | pass |
| typescript/dynamic-import | Core | block | MQ002 | block |
| typescript/dynamic-import | Shell | block | MQ003 | pass |
| typescript/dynamic-import | Infrastructure | pass | — | pass |
| typescript/require | Core | block | MQ002 | block |
| typescript/require | Shell | block | MQ003 | pass |
| typescript/adapter | Core | block | MQ002 | block |
| typescript/adapter | Shell | pass | — | pass |
| typescript/adapter-leak | Core | block | MQ001, MQ002 | block |
| typescript/adapter-leak | Shell | block | MQ003 | pass |
| typescript/shell-orchestration | Shell | pass | — | pass |
| typescript/port | Core | review | MQ001U | review |
| typescript/port | Shell | pass | — | pass |
| typescript/delegate | Core | review | MQ001U | review |
| typescript/computed-import | Core | review | MQ001U | review |
| typescript/mixed | Core | block | MQ001, MQ001U, MQ002 | block |
| typescript/data | Core | pass | — | pass |
| typescript/same-name | Core | pass | — | pass |
| typescript/buffer-data | Core | pass | — | pass |
| typescript/unknown-call | Core | review | MQ001U | review |
| typescript/optional-ack | Core | block | MQ001, MQ002 | block |
| typescript/method-reference | Shell | block | MQ003 | pass |
| typescript/adapter-object | Core | block | MQ002 | block |
| typescript/adapter-object | Shell | block | MQ003 | pass |
| typescript/import-equals | Core | block | MQ002 | block |
| typescript/import-equals | Shell | block | MQ003 | pass |
| typescript/import-equals | Infrastructure | pass | — | pass |
| typescript/namespace-leak | Core | block | MQ002 | block |
| typescript/namespace-leak | Shell | block | MQ003 | pass |
| typescript/element-leak | Shell | block | MQ003 | pass |
| typescript/destructured-leak | Shell | block | MQ003 | pass |
| typescript/returned-leak | Core | block | MQ002 | block |
| typescript/returned-leak | Shell | block | MQ003 | pass |
| typescript/named-reexport | Core | block | MQ002 | block |
| typescript/named-reexport | Shell | block | MQ003 | pass |
| typescript/star-reexport | Core | block | MQ002 | block |
| typescript/star-reexport | Shell | block | MQ003 | pass |
| typescript/type-query-leak | Shell | block | MQ003 | pass |
| typescript/adapter-reexport | Shell | pass | — | pass |
| typescript/abstract-port | Core | review | MQ001U | review |
| typescript/abstract-port | Shell | pass | — | pass |
| typescript/concrete-class | Core | pass | — | pass |
| typescript/port-callback | Core | review | MQ001U | review |
| typescript/port-callback | Shell | pass | — | pass |
| typescript/delegate-callback | Core | review | MQ001U | review |
| typescript/indirect-call | Core | review | MQ001U | review |
| typescript/known-callback | Core | pass | — | pass |
| typescript/returned-callback | Core | pass | — | pass |
