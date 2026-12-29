# IAM05 · Paired observations

[Method](../README.md) · [Payload markers and committed changes](evidence.jsonl)

| Case | Guard | HTTP | RabbitMQ decision | Write increments per path |
|---|---|---|---|---:|
| own read | Full | 200 Allowed | 200 Allowed | 0 |
| own write | Full | 200 Allowed | 200 Allowed | 1 |
| second owner | Full | 200 Allowed | 200 Allowed | 1 |
| foreign read | Full | 403 Owner | 403 Owner | 0 |
| foreign read | SkipOwner | 200 Allowed | 200 Allowed | 0 |
| foreign write | Full | 403 Owner | 403 Owner | 0 |
| foreign write | SkipOwner | 200 Allowed | 200 Allowed | 1 |
| owner read only | Full | 200 Allowed | 200 Allowed | 0 |
| owner lacks write | Full | 403 Permission | 403 Permission | 0 |
| no order | Full | 404 Missing | 404 Missing | 0 |
| unsigned | Full | 401 Unauthenticated | 401 Unauthenticated | 0 |
| user on service order | Full | 403 Owner | 403 Owner | 0 |
