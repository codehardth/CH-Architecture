# POC-MQ02 · Rolling deployment results

[Method](../README.md) · [Scenarios](../fixtures.mjs) · [Evidence](evidence.json)

53 scenarios · 7 pass · 31 block · 5 review · 10 check-failed

24 blocked scenarios passed both the baseline and target checks. Cross-version checks exposed the incompatibility.
In 19 scenarios a generated message exposed a mismatch that the supplied examples for that route and phase missed.

| Scenario | Baseline | Producer first | Consumer first | Target | Overall | First finding |
|---|---|---|---|---|---|---|
| unchanged | pass | pass | pass | pass | pass | — |
| optional-closed | pass | block | pass | pass | block | payload additionalProperties |
| optional-tolerant | pass | pass | pass | pass | pass | — |
| open-writer-new-constraint | pass | pass | block | pass | block | payload type |
| new-required | pass | block | block | pass | block | payload additionalProperties |
| removed-required | pass | block | block | pass | block | payload required |
| required-to-optional | pass | block | pass | pass | block | payload required |
| integer-to-number | pass | block | pass | pass | block | payload type |
| integer-to-string | pass | block | block | pass | block | payload type |
| lower-minimum | pass | block | pass | pass | block | payload minimum |
| new-maximum | pass | pass | block | pass | block | payload maximum |
| shorter-id | pass | block | pass | pass | block | payload minLength |
| longer-id-required | pass | pass | block | pass | block | payload minLength |
| id-max-length | pass | pass | block | pass | block | payload maxLength |
| writer-narrows | pass | pass | pass | pass | pass | — |
| reader-widens | pass | pass | pass | pass | pass | — |
| enum-widens | pass | block | pass | pass | block | payload enum |
| enum-narrows | pass | pass | block | pass | block | payload enum |
| nested-required | pass | pass | block | pass | block | payload required |
| array-items | pass | block | pass | pass | block | payload minLength |
| array-length | pass | pass | block | pass | block | payload maxItems |
| header-added | pass | block | pass | pass | block | headers additionalProperties |
| header-optional | pass | block | pass | pass | block | headers required |
| reader-requires-header | pass | pass | block | block | block | headers required |
| missing-header-contract | pass | block | pass | pass | block | headers required |
| reader-undocumented-headers | pass | pass | pass | pass | pass | — |
| producer-omits-headers | pass | pass | pass | pass | pass | — |
| changed-address | pass | block | block | pass | block | missing-route |
| changed-event | pass | block | block | pass | block | missing-route |
| changed-transport | pass | block | block | pass | block | missing-route |
| missing-publication | pass | block | pass | block | block | missing-route |
| unsubscribed-publication | pass | pass | pass | pass | pass | — |
| new-subscription | pass | pass | review | pass | review | awaiting-producer |
| late-publication | block | pass | block | pass | block | missing-route |
| unpublished-subscription | pass | pass | block | block | block | missing-route |
| removed-subscription | pass | pass | pass | pass | review | subscription removed |
| second-event-incompatible | pass | pass | block | block | block | payload maximum |
| baseline-broken | block | block | pass | pass | block | payload maximum |
| sample-breaks | pass | block | pass | pass | block | payload minimum |
| pattern-unproven | pass | pass | review | review | review | unproven |
| large-bound-unproven | pass | pass | review | review | review | unproven |
| typed-extra-fields | pass | pass | review | review | review | unproven |
| block-over-review | pass | pass | block | block | block | payload maximum |
| bad-producer-example | — | — | — | — | check-failed | invalid-example |
| no-producer-example | — | — | — | — | check-failed | missing-example |
| wrong-direction | — | — | — | — | check-failed | wrong-direction |
| missing-binding | — | — | — | — | check-failed | missing-binding |
| ambiguous-route | — | — | — | — | check-failed | duplicate-route |
| external-ref | — | — | — | — | check-failed | unsupported-ref |
| schema-ref | — | — | — | — | check-failed | unsupported-ref |
| broken-ref | — | — | — | — | check-failed | invalid-asyncapi |
| unbound-message | — | — | — | — | check-failed | unused-message |
| unknown-schema-keyword | — | — | — | — | check-failed | invalid-schema |
