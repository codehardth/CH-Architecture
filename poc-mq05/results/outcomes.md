# POC-MQ05 · Observed results

[Experiment](../README.md) · [Observed counters and database state](evidence.json)

Each row reached Wolverine once. The redelivery case starts with a separate AMQP get and requeue.
Calls include the initial attempt. The first checkpoint holds the handler before it writes or throws.
Follow-ups use the previous queue's terminal counters as their baseline.
"RabbitMQ" is the rejected delivery with `x-death`. "RabbitMQ copy" is published by Wolverine without it.

| # | Scenario | Mode | ACK while held | Inbox while held | Calls | Redelivered | Final ACK | Final inbox | Effect | Dead letter | Verdict |
|---|---|---|---:|---|---:|---:|---:|---|---:|---|---|
| 1 | inline success | Inline | 0 | — | 1 | 0 | 1 | — | 1 | — | Pass |
| 2 | durable success | Durable | 1 | Incoming | 1 | 0 | 1 | Handled | 1 | — | Pass |
| 3 | buffer only | Buffered | 1 | — | 1 | 0 | 1 | — | 1 | — | Control · EarlyAck |
| 4 | inline recovery | Inline | 0 | — | 2 | 0 | 1 | — | 1 | — | Pass |
| 5 | durable last attempt | Durable | 1 | Incoming | 3 | 0 | 1 | Handled | 1 | — | Pass |
| 6 | inline exhausted | Inline | 0 | — | 3 | 0 | 0 | — | 0 | RabbitMQ | Pass |
| 7 | durable exhausted | Durable | 1 | Incoming | 3 | 0 | 1 | — | 0 | PostgreSQL | Pass |
| 8 | inline invalid | Inline | 0 | — | 1 | 0 | 0 | — | 0 | RabbitMQ | Pass |
| 9 | durable invalid | Durable | 1 | Incoming | 1 | 0 | 1 | — | 0 | PostgreSQL | Pass |
| 10 | retry invalid | Durable | 1 | Incoming | 2 | 0 | 1 | — | 0 | PostgreSQL | Control · RetriedPermanent |
| 11 | stop early | Durable | 1 | Incoming | 2 | 0 | 1 | — | 0 | PostgreSQL | Control · ShortBudget |
| 12 | over budget | Inline | 0 | — | 4 | 0 | 0 | — | 0 | RabbitMQ | Control · ExtraAttempt |
| 13 | discard invalid | Inline | 0 | — | 1 | 0 | 1 | — | 0 | — | Control · LostPoison |
| 14 | broker redelivery | Durable | 1 | Incoming | 1 | 1 | 1 | Handled | 1 | — | Pass |
| 15 | inline invalid, stored | Inline | 0 | — | 1 | 0 | 1 | — | 0 | PostgreSQL | Pass |
| 16 | durable invalid, native | Durable | 1 | Incoming | 1 | 0 | 1 | Handled | 0 | RabbitMQ copy | Pass |
| 17 | buffered invalid, stored | Buffered | 1 | — | 1 | 0 | 1 | — | 0 | PostgreSQL | Control · EarlyAck |
| 18 | buffered invalid, native | Buffered | 1 | — | 1 | 0 | 1 | — | 0 | RabbitMQ copy | Control · EarlyAck |
| 19 | after inline exhausted | Inline | — | — | 1 | 0 | 1 | — | 1 | — | Pass |
| 20 | after durable exhausted | Durable | — | — | 1 | 0 | 1 | Handled | 1 | — | Pass |
