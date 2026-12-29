# POC-14N · End-to-end side effects

[Replay](delivery.py) · [DISC05 observations](../../discovery/poc-disc05/results/evidence.json) · [Run](../poc-14k/README.md#run-all-six-experiments)

The producer persists a command and its domain event with [14P](../poc-14p/README.md). The harness reads the committed outbox from a new connection. It replays DISC05 baseline and fanout receipts for Wolverine and MassTransit against a separate SQLite consumer. The declared contract, exchange, destinations and handler identities are compared with the receipt evidence. Unexercised contracts have no delivery claim.

Each endpoint receives the event twice, modeling a lost acknowledgement after commit. The consumer records the attempt, event ID, queue, handler and amount. A unique inbox key and the corresponding effect commit together. The verifier compares multiplicities by attempt and requires one effect per event and endpoint.

Four reference cases passed. Ten changes were detected, covering the outbox command, missing receipt, wrong handler, changed exchange, wrong contract, changed retry ID, repeated attempt number, disabled deduplication, changed queue durability and missing destination. A single fault can create several gaps. The [snapshot](../poc-14k/results/evidence.json) includes a fanout example with four deliveries and two effects.

The original DISC05 route observations came from live deployments. This retry experiment runs offline. No live broker was started and no historical delivery was assigned the synthetic event ID as a real observation.
