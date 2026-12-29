# IAM07 · Paired observations

[Method](../README.md) · [Payload markers and committed changes](evidence.jsonl)

| Case | Guard | HTTP | RabbitMQ decision | Write increments per path |
|---|---|---|---|---:|
| authorized service | Full | 200 Allowed | 200 Allowed | 1 |
| unlisted client | Full | 403 Client | 403 Client | 0 |
| unlisted client | SkipClient | 200 Allowed | 200 Allowed | 1 |
| absent scope | Full | 403 Scope | 403 Scope | 0 |
| absent scope | SkipScope | 200 Allowed | 200 Allowed | 1 |
| read outside contract | Full | 403 Operation | 403 Operation | 0 |
| read outside contract | SkipOperation | 200 Allowed | 200 Allowed | 0 |
| read role only | Full | 403 Permission | 403 Permission | 0 |
| wrong audience | Full | 401 Unauthenticated | 401 Unauthenticated | 0 |
| personal order | Full | 403 ServiceResource | 403 ServiceResource | 0 |
| empty credentials | Full | 401 Unauthenticated | 401 Unauthenticated | 0 |
