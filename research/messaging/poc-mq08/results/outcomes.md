# POC-MQ08 · Observed results

[Experiment](../README.md) · [Persisted checkpoints and participant journals](evidence.json)

Commands include failed and repeated attempts. R reserves two units, C charges 1,200 cents,
L releases the reservation and F refunds the payment. Held and net cents are signed sums of
committed effects. A positive amount remains charged, a negative amount indicates excess refunds.
A held reply loads the saga before a competing reply commits, then loses its write and is retried.
The verdict checks every recorded checkpoint, including those before a late reply arrives.

| Case | Commands | Final phase | Held | Net cents | Verdict | Reason |
|---|---|---|---:|---:|---|---|
| confirmed | R → C | Confirmed | 2 | 1200 | Pass | Sale |
| out-of-stock | R | Cancelled | 0 | 0 | Pass | Balanced |
| declined | R → C → L | Cancelled | 0 | 0 | Pass | Balanced |
| early-timer | R → C | Confirmed | 2 | 1200 | Pass | Sale |
| timer-after-sale | R → C | Confirmed | 2 | 1200 | Pass | Sale |
| late-reservation | R → L | Cancelled | 0 | 0 | Pass | Balanced |
| late-out-of-stock | R | Cancelled | 0 | 0 | Pass | Balanced |
| late-decline | R → C → L | Cancelled | 0 | 0 | Pass | Balanced |
| late-capture | R → C → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| reverse-compensations | R → C → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| scheduled-timeout | R → C → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| deadline-beats-capture | R → C → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| capture-beats-deadline | R → C | Confirmed | 2 | 1200 | Pass | Sale |
| duplicate-replies | R → C | Confirmed | 2 | 1200 | Pass | Sale |
| duplicate-timeouts | R → C → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| redelivered-charge | R → C → C | Confirmed | 2 | 1200 | Pass | Sale |
| redelivered-compensations | R → C → L → F → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| restart-before-reply | R → C → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| refund-retry | R → C → L → F → F | Cancelled | 0 | 0 | Pass | Balanced |
| release-retry | R → L → L | Cancelled | 0 | 0 | Pass | Balanced |
| both-compensations-retry | R → C → L → F → L → F | Cancelled | 0 | 0 | Pass | Balanced |
| stale-refund-failure | R → C → L → F → F | Cancelled | 0 | 0 | Pass | Balanced |
| stale-release-failure | R → L → L | Cancelled | 0 | 0 | Pass | Balanced |
| foreign-reply | R → C → L | Cancelled | 0 | 0 | Pass | Balanced |
| unknown-payment | R → C → L | Compensating | 0 | 1200 | Review | AwaitingReply |
| refund-unresolved | R → C → L → F | Compensating | 0 | 1200 | Review | CompensationFailed |
| release-unresolved | R → L | Compensating | 2 | 0 | Review | CompensationFailed |
| timeout-is-decline | R → C → L | Cancelled | 0 | 1200 | Block | MoneyRetained |
| forget-release | R → C | Cancelled | 2 | 0 | Block | StockRetained |
| forget-refund | R → C → L | Cancelled | 0 | 1200 | Block | MoneyRetained |
| reopen-on-late-capture | R → C → L | Confirmed | 0 | 1200 | Block | Reopened |
| double-charge | R → C → C | Confirmed | 2 | 2400 | Block | RepeatedCharge |
| double-release | R → L → L | Cancelled | -2 | 0 | Block | RepeatedRelease |
| double-refund | R → C → L → F → F | Cancelled | 0 | -1200 | Block | RepeatedRefund |
| unfenced-retry | R → C → L → F → F | Compensating | 0 | 0 | Block | LostConfirmation |
| unfenced-release-retry | R → L → L | Compensating | 0 | 0 | Block | LostConfirmation |
| wrong-checkout | R → C | Confirmed | 2 | 0 | Block | UnbackedSale |
