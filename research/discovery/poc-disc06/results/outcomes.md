# POC-DISC06 · Resolution results

[Method](../README.md) · [Traces](evidence.json) · [HTTP policy](../http.yaml) · [Messaging policy](../messaging.yaml)

Each column counts individual targets on 2027-03-31, the last valid UTC day. Snapshot findings and unused or stale exceptions are reported separately.

| Input | Layer | Pass | Review | Block |
|---|---|---:|---:|---:|
| IAM02 | Defaults | 12 | 15 | 0 |
| IAM02 | Conventions | 7 | 3 | 17 |
| IAM02 | With exceptions | 10 | 3 | 14 |
| DISC05 | Defaults | 11 | 8 | 0 |
| DISC05 | Conventions | 2 | 8 | 9 |
| DISC05 | With exceptions | 8 | 8 | 3 |

An expired entry blocks the supplied policy even if its target has disappeared. The last column repeats each evaluation on 2027-04-01. The same two example exceptions are reused across independent snapshots.

| Snapshot | Defaults | Conventions | With exceptions | Exception state | Day after |
|---|---|---|---|---|---|
| IAM02 run 1 | Review | Block | Block | Applied | Block |
| IAM02 run 2 | Review | Block | Block | Applied | Block |
| IAM02 run 3 | Review | Block | Block | Applied | Block |
| Wolverine / baseline | Pass | Block | Pass | Applied | Block |
| Wolverine / changed publisher | Pass | Block | Pass | Applied | Block |
| Wolverine / moved queue | Pass | Block | Block | Unused | Block |
| Wolverine / moved exchange | Pass | Block | Pass | Applied | Block |
| Wolverine / replaced handler | Pass | Block | Block | Unused | Block |
| Wolverine / fanout | Pass | Block | Pass | Applied | Block |
| Wolverine / temporary queue | Pass | Block | Pass | Applied | Block |
| Wolverine / buffered | Pass | Block | Block | Mismatch | Block |
| Wolverine / persistent inbox | Pass | Pass | Review | Mismatch | Block |
| Wolverine / storage without inbox | Pass | Block | Pass | Applied | Block |
| MassTransit / baseline | Review | Review | Review | Unused | Block |
| MassTransit / changed publisher | Review | Review | Review | Unused | Block |
| MassTransit / moved queue | Review | Review | Review | Unused | Block |
| MassTransit / moved exchange | Review | Review | Review | Unused | Block |
| MassTransit / replaced handler | Review | Review | Review | Unused | Block |
| MassTransit / fanout | Review | Review | Review | Unused | Block |
| MassTransit / temporary queue | Review | Review | Review | Unused | Block |
