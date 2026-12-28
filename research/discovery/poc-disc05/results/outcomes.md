# POC-DISC05 · Framework discovery results

[Experiment](../README.md) · [Observations](evidence.json) · [Wolverine traffic graph](graph.json)

Verified 17 isolated deployments, 17 publications and 19 handler receipts.

Each row exercised OrderPlaced. Both frameworks also resolved OrderCancelled to cancellations. That lookup supplies no evidence of a publication. Each comparison uses its own framework baseline.

| Framework | Scenario | Publisher | Exchange | Destinations | Queue durable | Processing | vs baseline | Difference |
|---|---|---|---|---|---|---|---|---|
| Wolverine | baseline | checkout | orders | stock | True | Inline | Pass | — |
| Wolverine | changed publisher | backoffice | orders | stock | True | Inline | Block | PublisherChanged |
| Wolverine | moved queue | checkout | orders | warehouse | True | Inline | Block | AddedQueue, RemovedQueue |
| Wolverine | moved exchange | checkout | sales | stock | True | Inline | Block | RouteChanged |
| Wolverine | replaced handler | checkout | orders | stock | True | Inline | Block | HandlerChanged |
| Wolverine | fanout | checkout | orders | audit, stock | True | Inline | Block | AddedQueue |
| Wolverine | temporary queue | checkout | orders | stock | False | Inline | Block | QueueDurabilityChanged |
| Wolverine | buffered | checkout | orders | stock | True | BufferedInMemory | Block | ProcessingChanged |
| Wolverine | persistent inbox | checkout | orders | stock | True | Durable | Block | ProcessingChanged |
| Wolverine | storage without inbox | checkout | orders | stock | True | Inline | Pass | — |
| MassTransit | baseline | checkout | orders | stock | True | Unknown | Review | — |
| MassTransit | changed publisher | backoffice | orders | stock | True | Unknown | Block | PublisherChanged |
| MassTransit | moved queue | checkout | orders | warehouse | True | Unknown | Block | AddedQueue, RemovedQueue |
| MassTransit | moved exchange | checkout | sales | stock | True | Unknown | Block | RouteChanged |
| MassTransit | replaced handler | checkout | orders | stock | True | Unknown | Block | HandlerChanged |
| MassTransit | fanout | checkout | orders | audit, stock | True | Unknown | Block | AddedQueue |
| MassTransit | temporary queue | checkout | orders | stock | False | Unknown | Block | QueueDurabilityChanged |

All 14 changes were intentional. MassTransit retained UnknownProcessing in all seven cases. The PostgreSQL check found a Handled inbox row for the Wolverine persistent case. Storage without inbox used the same database setup with an Inline listener and left no row. A null inboxRow means the lab did not query an inbox for that case.
