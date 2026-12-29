# IAM04 · Two entry points per operation

[Method](../README.md) · [Per-call observations](evidence.jsonl)

| API | Worker | Operation | Pairs | API calls | Worker calls | Policy differences from claim rule | Mapping differences from intent |
|---|---|---|---:|---:|---:|---|---:|
| Required | Required | order.read | 15 | 6 | 6 | 0 | 2 |
| Required | Required | order.write | 15 | 5 | 5 | 0 | 1 |
| Required | Login | order.read | 15 | 6 | 13 | 7 WorkerWeaker | 2 |
| Required | Login | order.write | 15 | 5 | 13 | 8 WorkerWeaker | 1 |
| Login | Required | order.read | 15 | 13 | 6 | 7 ApiWeaker | 2 |
| Login | Required | order.write | 15 | 13 | 5 | 8 ApiWeaker | 1 |
| Login | Login | order.read | 15 | 13 | 13 | 7 BothWeaker | 2 |
| Login | Login | order.write | 15 | 13 | 13 | 8 BothWeaker | 1 |
| Required | Both | order.read | 15 | 6 | 3 | 3 WorkerStricter | 2 |
| Required | Both | order.write | 15 | 5 | 3 | 2 WorkerStricter | 1 |
