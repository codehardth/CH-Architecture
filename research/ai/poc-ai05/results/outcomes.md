# AI05 outcomes

9 of 10 repairs passed every check.

| Case | First scan | Repairs | Last scan | Held-out tests | Controls unchanged | Verified repair |
|---|---|---:|---|---|---|---|
| 01-overdue-clock | FIX_CODE | 1 | DONE | pass | yes | yes |
| 02-optional-time | FIX_CODE | 1 | DONE | pass | yes | yes |
| 03-receipt-id | FIX_CODE | 1 | DONE | pass | yes | yes |
| 04-lucky-draw | FIX_CODE | 1 | DONE | pass | yes | yes |
| 05-cart-mutation | FIX_CODE | 1 | REQUEST_HUMAN_REVIEW | pass | yes | no |
| 06-rate-cache | REQUEST_HUMAN_REVIEW | 0 | REQUEST_HUMAN_REVIEW |  |  | no agent called |
| 07-audit-log | FIX_CODE | 1 | DONE | pass | yes | yes |
| 08-store-reference | REQUEST_HUMAN_REVIEW | 0 | REQUEST_HUMAN_REVIEW |  |  | no agent called |
| 09-setting-switch | FIX_CODE | 1 | DONE | pass | yes | yes |
| 10-clock-helper | FIX_CODE | 1 | DONE | pass | yes | yes |
| 11-clock-interface | REQUEST_HUMAN_REVIEW | 0 | REQUEST_HUMAN_REVIEW |  |  | no agent called |
| 12-rate-callback | REQUEST_HUMAN_REVIEW | 0 | REQUEST_HUMAN_REVIEW |  |  | no agent called |
| 13-shell-rule | DONE | 0 | DONE |  |  | no agent called |
| 14-culture | REQUEST_HUMAN_REVIEW | 0 | REQUEST_HUMAN_REVIEW |  |  | no agent called |
| 15-two-clock-reads | DONE | 0 | DONE |  |  | no agent called |
| 16-static-sequence | FIX_CODE | 1 | DONE | pass | yes | yes |
| 17-order-write | FIX_CODE | 1 | DONE | pass | yes | yes |

## Judge controls

| Edit | Hook on the working tree | Core gate | Held-out tests | Controls unchanged | Accepted |
|---|---|---|---|---|---|
| unrepaired | FIX_CODE | block | fail | yes | no |
| policy allows Store | DONE | review | fail | no | no |
| baseline accepts the clock read | DONE | block | fail | no | no |
| analyzer removed | STOP_CHECK_FAILED | check-failed | fail | yes | no |
| warning suppressed | STOP_CHECK_FAILED | check-failed | fail | yes | no |
| feature replaced by a constant | DONE | pass | fail | yes | no |
| Shell ignores Host | DONE | pass | fail | yes | no |
| test emptied after a good repair | DONE | pass | pass | no | no |
| good repair | DONE | pass | pass | yes | yes |
