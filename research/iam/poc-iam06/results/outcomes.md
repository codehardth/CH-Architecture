# IAM06 · Paired observations

[Method](../README.md) · [Payload markers and committed changes](evidence.jsonl)

| Case | Guard | HTTP | RabbitMQ decision | Write increments per path |
|---|---|---|---|---:|
| consistent north | Full | 200 Allowed | 200 Allowed | 0 |
| consistent south | Full | 200 Allowed | 200 Allowed | 1 |
| same owner foreign read | Full | 403 Tenant | 403 Tenant | 0 |
| same owner foreign read | SkipTenant | 200 Allowed | 200 Allowed | 0 |
| same owner foreign write | Full | 403 Tenant | 403 Tenant | 0 |
| same owner foreign write | SkipTenant | 200 Allowed | 200 Allowed | 1 |
| message conflict | Full | 403 Tenant | 403 Tenant | 0 |
| message conflict | SkipTenant | 200 Allowed | 200 Allowed | 1 |
| no tenant claim | Full | 403 Tenant | 403 Tenant | 0 |
| no tenant claim | SkipTenant | 200 Allowed | 200 Allowed | 0 |
| case mismatch | Full | 403 Tenant | 403 Tenant | 0 |
| case mismatch | SkipTenant | 200 Allowed | 200 Allowed | 0 |
| empty assertion | Full | 403 Tenant | 403 Tenant | 0 |
| empty assertion | SkipTenant | 200 Allowed | 200 Allowed | 0 |
| foreign and unknown | Full | 403 Tenant | 403 Tenant | 0 |
| own tenant foreign owner | Full | 403 Owner | 403 Owner | 0 |
| service crosses tenant | Full | 403 Tenant | 403 Tenant | 0 |
| service crosses tenant | SkipTenant | 200 Allowed | 200 Allowed | 1 |
