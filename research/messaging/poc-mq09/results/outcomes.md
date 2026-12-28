# POC-MQ09 · Measured drift

[Experiment](../README.md) · [Captured inputs and exact deltas](evidence.json) · [Independent expectations](../Comparisons.cs)

Verified 34 comparisons. Pass 4, Block 24, Review 6.
The 14 Wolverine traces and 6 access profiles are reused across comparisons.
RabbitMQ allowed 24 of 72 operations and refused 48.

MQ06 evaluates only the candidate traffic and bindings. MQ09 also checks permissions and coverage across both revisions.
Unverified means a comparison lacked evidence on one side. A proven violation in the candidate still blocks.

| # | Change | MQ06 | MQ09 | Introduced | Persistent | Resolved | Unverified | Coverage or cycle |
|---|---|---|---|---|---|---|---|---|
| 1 | Same evidence | Pass | Pass | — | — | — | — | — |
| 2 | Reordered sends and repeat publication | Pass | Pass | — | — | — | — | — |
| 3 | Different ACL expression with identical measured rights | Pass | Pass | — | — | — | — | — |
| 4 | Publisher replaced | Block | Block | `WrongPublisher OrderCreated/analytics` | — | — | — | `Cycle observed` |
| 5 | Second publisher | Block | Block | `MultiplePublishers OrderCreated` · `WrongPublisher OrderCreated/analytics` | — | — | — | `Cycle observed` |
| 6 | Key case changed | Block | Block | `MissingReceiver OrderCreated/stock/inventory` · `WrongKey OrderCreated/Order.created` | — | — | — | — |
| 7 | New event on an existing key | Block | Block | `UnknownEvent OrderImported` | — | — | — | — |
| 8 | Binding sends an extra copy | Block | Block | `ExtraBinding reports/order.*` · `ExtraReceiver OrderCreated/reports/analytics` | — | — | — | — |
| 9 | Broader binding with identical deliveries | Block | Block | `ExtraBinding stock/order.#` · `MissingBinding stock/order.created` | — | — | — | — |
| 10 | Unused binding | Block | Block | `ExtraBinding reports/refund.*` | — | — | — | — |
| 11 | Business route removed | Block | Block | `MissingBinding reports/stock.reserved` · `MissingReceiver StockReserved/reports/analytics` | — | — | — | — |
| 12 | Extra copy retained without a handler | Block | Block | `ExtraBinding pending/order.created` · `NoListener OrderCreated/pending` | — | — | — | — |
| 13 | Swap the services on unchanged queues | Block | Block | `ExtraReceiver OrderCreated/stock/analytics` · `ExtraReceiver StockReserved/reports/inventory` · `MissingReceiver OrderCreated/stock/inventory` · `MissingReceiver StockReserved/reports/analytics` | — | — | — | `Cycle observed` |
| 14 | Event not exercised | Review | Review | — | — | — | — | `NotObserved OrderCreated` |
| 15 | Extra queue read | Pass | Block | `ExtraGrant read/analytics/stock` | — | — | — | — |
| 16 | Extra publish key on permitted exchange | Pass | Block | `ExtraGrant publish/inventory/order.created` | — | — | — | — |
| 17 | Required read denied | Pass | Block | `Denied read/inventory/stock` | — | — | — | — |
| 18 | Required topic denied | Pass | Block | `Denied publish/orders/order.created` | — | — | — | — |
| 19 | Publish and binding expand together | Block | Block | `ExtraBinding reports/order.*` · `ExtraGrant publish/inventory/order.created` · `ExtraReceiver OrderCreated/reports/analytics` | — | — | — | — |
| 20 | Read expansion and routing drift hit the same reader | Block | Block | `ExtraBinding reports/order.*` · `ExtraGrant read/analytics/stock` · `ExtraReceiver OrderCreated/reports/analytics` | — | — | — | — |
| 21 | Persistent grant still blocks | Pass | Block | — | `ExtraGrant read/analytics/stock` | — | — | — |
| 22 | Extra grant removed | Pass | Pass | — | — | `ExtraGrant read/analytics/stock` | — | — |
| 23 | Ownership repaired while access expands | Pass | Block | `ExtraGrant read/analytics/stock` | — | `WrongPublisher OrderCreated/analytics` | — | — |
| 24 | New route with old owner drift and repaired grant | Block | Block | `ExtraBinding reports/order.*` · `ExtraReceiver OrderCreated/reports/analytics` | `WrongPublisher OrderCreated/analytics` | `ExtraGrant read/analytics/stock` | — | `Cycle observed` |
| 25 | Unsent event cannot prove owner repair | Review | Review | — | — | — | `WrongPublisher OrderCreated/analytics` | `NotObserved OrderCreated` |
| 26 | Unobserved baseline cannot prove new ownership drift | Block | Block | — | — | — | `WrongPublisher OrderCreated/analytics` | `BaseNotObserved OrderCreated` · `Cycle observed` |
| 27 | No measurement cannot prove revocation | Pass | Review | — | — | — | `ExtraGrant read/analytics/stock` | `Unmeasured read/analytics/stock` |
| 28 | No baseline measurement cannot date a grant | Pass | Block | — | — | — | `ExtraGrant read/analytics/stock` | `BaseUnmeasured read/analytics/stock` |
| 29 | An incomplete check cannot hide a wrong publisher | Block | Block | `WrongPublisher OrderCreated/analytics` | — | — | — | `Cycle observed` · `Unmeasured read/analytics/stock` |
| 30 | ACL exposure while the event is silent | Review | Block | `ExtraGrant read/analytics/stock` | — | — | — | `NotObserved OrderCreated` |
| 31 | Undeclared event still sent | Block | Block | — | `UnknownEvent OrderImported` | — | — | — |
| 32 | Undeclared event not seen again | Pass | Review | — | — | — | `UnknownEvent OrderImported` | `NotObserved OrderImported` |
| 33 | Unsent event cannot prove that the second publisher stopped | Review | Review | — | — | — | `MultiplePublishers OrderCreated` · `WrongPublisher OrderCreated/analytics` | `NotObserved OrderCreated` |
| 34 | Event seen again after an unobserved baseline | Pass | Review | — | — | — | — | `BaseNotObserved OrderCreated` |

## Possible undeclared paths in the candidate

A permitted publish key, matching queue binding and permitted reader together support each path. Handler deliveries are recorded separately in the JSON traces.

| # | Publisher | Key | Queue | Reader |
|---|---|---|---|---|
| 8 | orders | order.created | reports | analytics |
| 15 | orders | order.created | stock | analytics |
| 16 | inventory | order.created | stock | inventory |
| 19 | inventory | order.created | reports | analytics |
| 19 | inventory | order.created | stock | inventory |
| 19 | orders | order.created | reports | analytics |
| 20 | orders | order.created | reports | analytics |
| 20 | orders | order.created | stock | analytics |
| 21 | orders | order.created | stock | analytics |
| 23 | orders | order.created | stock | analytics |
| 24 | orders | order.created | reports | analytics |
| 28 | orders | order.created | stock | analytics |
| 30 | orders | order.created | stock | analytics |
