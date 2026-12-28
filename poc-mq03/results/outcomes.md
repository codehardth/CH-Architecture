# POC-MQ03 · Transaction boundaries

[Method](../README.md) · [Evidence](evidence.json) · [Scenarios](../run.py)

23 cases · 17 reference passes · 6 blocked controls

The state columns count orders / outbox / marked sent / ready messages / receipts / reserved units.
Deliveries count only messages read during recovery. A blocked control remains blocked if a retry hides its original fault.

| Point | Stop | After stop | After recovery | Deliveries | Decision | Findings |
|---|---|---|---|---:|---|---|
| no-broker-config | completed | 1 / 1 / 0 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| order-inserted | SIGKILL | 0 / 0 / 0 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| outbox-inserted | SIGKILL | 0 / 0 / 0 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| order-committed | SIGKILL | 1 / 1 / 0 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| reject-order | constraint-rejected | 0 / 0 / 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 / 0 / 0 | 0 | pass | — |
| relay-locked | SIGKILL | 1 / 1 / 0 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| unroutable | unroutable | 1 / 1 / 0 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| broker-confirmed | SIGKILL | 1 / 1 / 0 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 2 | pass | — |
| outbox-marked | SIGKILL | 1 / 1 / 0 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 2 | pass | — |
| relay-committed | SIGKILL | 1 / 1 / 1 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| message-received | SIGKILL | 1 / 1 / 1 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| inbox-inserted | SIGKILL | 1 / 1 / 1 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| reservation-inserted | SIGKILL | 1 / 1 / 1 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| reject-reservation | constraint-rejected | 1 / 1 / 1 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| inventory-committed | SIGKILL | 1 / 1 / 1 / 1 / 1 / 1 | 1 / 1 / 1 / 0 / 1 / 1 | 1 | pass | — |
| acknowledged | SIGKILL | 1 / 1 / 1 / 0 / 1 / 1 | 1 / 1 / 1 / 0 / 1 / 1 | 0 | pass | — |
| normal | completed | 1 / 1 / 1 / 0 / 1 / 1 | 1 / 1 / 1 / 0 / 1 / 1 | 0 | pass | — |
| order-only | SIGKILL | 1 / 0 / 0 / 0 / 0 / 0 | 1 / 0 / 0 / 0 / 0 / 0 | 0 | block | order-without-event |
| publish-before-commit | SIGKILL | 0 / 0 / 0 / 1 / 0 / 0 | 1 / 1 / 1 / 0 / 1 / 1 | 2 | block | orphan-publication |
| mark-before-publish | SIGKILL | 1 / 1 / 1 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 0 / 0 | 0 | block | missing-delivery |
| ack-before-commit | SIGKILL | 1 / 1 / 1 / 0 / 0 / 0 | 1 / 1 / 1 / 0 / 0 / 0 | 0 | block | missing-delivery |
| receipt-only | SIGKILL | 1 / 1 / 1 / 1 / 1 / 0 | 1 / 1 / 1 / 0 / 1 / 0 | 1 | block | receipt-without-effect |
| effect-only | SIGKILL | 1 / 1 / 1 / 1 / 0 / 1 | 1 / 1 / 1 / 0 / 1 / 2 | 1 | block | effect-without-receipt, duplicate-effect |
