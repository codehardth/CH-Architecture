# POC-MQ06 · Observed results

[Experiment](../README.md) · [Rules, broker snapshots, receipts and service graphs](evidence.json)

Every verdict, finding and group of cycle members matched its expected value.
Deliveries count handler calls. Retained messages were read from a queue with zero consumers.
Cycle members are sorted by name and do not imply traversal order.

| # | Case | Published | Delivered | Retained | Decision | Findings | Cycle members |
|---|---|---:|---:|---:|---|---|---|
| 1 | one owner | 1 | 1 | 0 | Pass | — | — |
| 2 | approved fan-out | 1 | 2 | 0 | Pass | — | — |
| 3 | repeat publisher | 2 | 2 | 0 | Pass | — | — |
| 4 | acyclic chain | 2 | 2 | 0 | Pass | — | — |
| 5 | hash matches zero or many words | 2 | 2 | 0 | Pass | — | — |
| 6 | overlapping bindings, one queue | 1 | 1 | 0 | Pass | — | — |
| 7 | star stops at one word | 2 | 2 | 0 | Pass | — | — |
| 8 | wrong owner | 1 | 1 | 0 | Block | `WrongPublisher OrderCreated/billing` | — |
| 9 | two publishers | 2 | 2 | 0 | Block | `MultiplePublishers OrderCreated` · `WrongPublisher OrderCreated/billing` | — |
| 10 | undeclared event | 2 | 2 | 0 | Block | `UnknownEvent OrderCancelled` | — |
| 11 | wrong key still delivered | 1 | 1 | 0 | Block | `WrongKey OrderCreated/order.changed` | — |
| 12 | missing business route | 1 | 0 | 0 | Block | `MissingBinding stock/order.created` · `MissingReceiver OrderCreated/stock/inventory` | — |
| 13 | unapproved fan-out | 1 | 2 | 0 | Block | `ExtraBinding reports/order.#` · `ExtraReceiver OrderCreated/reports/analytics` | — |
| 14 | approved patterns leak a second event | 2 | 3 | 0 | Block | `ExtraReceiver OrderCancelled/stock/inventory` · `UnapprovedRoute OrderCancelled/stock/order.*` | — |
| 15 | unused extra binding | 1 | 1 | 0 | Block | `ExtraBinding reports/refund.*` | — |
| 16 | broader pattern, same receipt | 1 | 1 | 0 | Block | `ExtraBinding stock/order.*` · `MissingBinding stock/order.created` | — |
| 17 | queue without a consumer | 1 | 0 | 1 | Block | `MissingReceiver OrderCreated/pending/inventory` · `NoListener OrderCreated/pending` | — |
| 18 | wrong service on the approved queue | 1 | 1 | 0 | Block | `ExtraReceiver OrderCreated/stock/inventory` · `MissingReceiver OrderCreated/stock/warehouse` | — |
| 19 | owner not exercised | 1 | 1 | 0 | Review | `NotObserved StockReserved` | — |
| 20 | self subscription | 1 | 1 | 0 | Review | — | orders |
| 21 | three-service cycle with downstream reader | 3 | 4 | 0 | Review | — | billing, inventory, orders |
| 22 | unapproved return route closes a cycle | 2 | 3 | 0 | Block | `ExtraBinding sales/stock.*` · `ExtraReceiver StockReserved/sales/orders` | inventory, orders |
| 23 | approved pattern leaks an unsent event | 1 | 1 | 0 | Block | `NotObserved OrderCancelled` · `UnapprovedRoute OrderCancelled/stock/order.*` | — |
