# Stream contract observations

{"pass":7,"block":23,"review":5,"check-failed":4} · 9 blocked captures accepted by the payload-only comparator

| Probe | Verdict | Reason | Any schema accepts |
|---|---|---|---|
| sse-utf8 | pass | matched | true |
| sse-crlf | pass | matched | true |
| sse-multiline | pass | matched | true |
| sse-batch | pass | matched | true |
| sse-bad-second | block | payload | false |
| sse-other-channel | block | event | true |
| sse-default | block | event | true |
| sse-reverse | block | direction | true |
| sse-type | block | payload | false |
| sse-missing | block | payload | true |
| sse-invalid-date | block | payload | false |
| sse-json | block | json | n/a |
| sse-utf8-error | block | utf8 | n/a |
| sse-heartbeat | review | no-event | n/a |
| sse-truncated | review | incomplete | n/a |
| sse-pending-tail | review | incomplete | true |
| sse-event-without-data | review | undispatched | true |
| sse-misspelled-data | review | undispatched | true |
| sse-bad-after-undispatched | block | payload | false |
| sse-id-and-retry-only | pass | matched | true |
| ws-send | pass | matched | true |
| ws-receive | pass | matched | true |
| ws-reverse-send | block | direction | true |
| ws-reverse-receive | block | direction | true |
| ws-unknown-event | block | event | true |
| ws-other-channel | block | event | true |
| ws-empty-id | block | payload | false |
| ws-wrong-schema | block | payload | true |
| ws-extra | block | payload | false |
| ws-negative | block | payload | false |
| ws-array | block | envelope | n/a |
| ws-extra-key | block | envelope | n/a |
| ws-syntax | block | json | n/a |
| ws-binary | block | binary | n/a |
| ws-wrong-path | block | channel | n/a |
| ws-missing-direction | check-failed | capture | n/a |
| broken-ref | check-failed | invalid-asyncapi | n/a |
| sse-contract | check-failed | sse-direction | n/a |
| name-collision | check-failed | unsupported-message | n/a |
