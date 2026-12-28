# POC-DISC04 · RabbitMQ discovery results

[Experiment](../README.md) · [Declaration](../fixtures/declared.json) · [Evidence](evidence.json) · [Graph](graph.json)

Verified 18 deployments. Pass 4, Block 14. 37 normal and 19 dead-letter deliveries. 53 controls.

Each deployment received one order.created publication on orders. The test rejected the stock copy without requeue. Each resulting copy carried x-death for that rejection. An empty exchange name selects the default exchange.

| # | Deployment | Initial queues | Dead-letter exchange | Key | After rejection | Verdict | Changes |
|---|---|---|---|---|---|---|---|
| 1 | baseline | audit, stock | `failure` | `rejected` | dead | Pass | — |
| 2 | higher priority policy | audit, stock | `failure` | `hold` | hold | Block | DeadLetterChanged |
| 3 | lower priority policy | audit, stock | `failure` | `rejected` | dead | Pass | — |
| 4 | argument masks policy change | audit, stock | `failure` | `rejected` | dead | Pass | — |
| 5 | exchange argument with policy key | audit, stock | `failure` | `rejected` | dead | Pass | — |
| 6 | argument redirects rejection | audit, stock | `failure` | `hold` | hold | Block | DeadLetterChanged |
| 7 | original key retained | audit, stock | `failure` | `order.created` | hold | Block | DeadLetterChanged |
| 8 | empty key explicit | audit, stock | `failure` | `""` | hold | Block | DeadLetterChanged |
| 9 | default exchange | audit, stock | `""` | `hold` | hold | Block | DeadLetterChanged |
| 10 | dead-letter fanout | audit, stock | `failure` | `rejected` | dead, hold | Block | ExchangeChanged |
| 11 | extra receiver | audit, hold, stock | `failure` | `rejected` | dead | Block | ExtraBinding |
| 12 | overlap to one queue | audit, stock | `failure` | `rejected` | dead | Block | ExtraBinding |
| 13 | remove exchange hop | stock | `failure` | `rejected` | dead | Block | MissingBinding |
| 14 | replace topic filter | audit, stock | `failure` | `rejected` | dead | Block | ExtraBinding, MissingBinding |
| 15 | return exchange hop | audit, stock | `failure` | `rejected` | dead | Block | ExtraBinding |
| 16 | reroute rejected key | audit, stock | `failure` | `rejected` | hold | Block | ExtraBinding, MissingBinding |
| 17 | same names across kinds | audit, events, stock | `failure` | `rejected` | dead | Block | ExtraBinding, ExtraExchange, ExtraQueue |
| 18 | argument exchange over policy | audit, stock | `events` | `rejected` | audit | Block | DeadLetterChanged |

## Model controls

Each check matched its expected result.

- Permutation preserves meaning
- Different virtual hosts
- Duplicate queue
- Conflicting exchange
- Duplicate binding
- Repeated policy name
- Queue key without exchange
- Queue durability
- Queue type
- Queue auto-delete
- Internal exchange
- Exchange durability
- Missing exchange
- Missing queue
- Dead exchange target absent
- Existing exchange has no matching key
- Default exchange has no named queue
- Removal of the only policy
- No unique policy winner
- A tie elsewhere leaves the stock route observable
- Queue arguments survive an unsupported pattern
- Unmodelled regular expression
- Known binding drift survives policy gap
- Unknown exchange kind
- Bindings that differ by arguments
- Inherited key into an exchange without queues
- Inherited key through an exchange hop
- A dead-letter key without an exchange is not drift
- Exchange auto-delete
- Binding to a missing exchange
- Binding from a missing exchange
- Operator policy cannot hide a redirect
- Unsupported policy scope leaves a redirect unproven
- Changed queue exchange is known without the policy
- Incomplete declaration
- Empty topology
- Policy for every queue
- Two exchange hops
- Missing internal flag resolved from exchange details
- Conflicting internal flag
- Conflicting exchange settings
- Exchange details from another host
- Star consumes one word
- Hash consumes zero words
- Multiple hashes terminate
- Empty key has no words
- Topic keys distinguish case
- Direct key is literal
- No configured dead lettering
- Default exchange routes by queue name
- DISC01 graph retains supported facts
- Topic graph alone misses a dead-letter policy change
- Identical filters on distinct exchanges
