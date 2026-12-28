# POC-09 · REST contract evidence

[Protocol](../README.md) · [Fixtures](../cases.yaml) · [Full evidence](evidence.json)

The unchanged v1 client was type-checked against each valid provider. A dash means no finding from that check. Invalid documents are not scored as compatible.

8 pass · 17 block · 4 check-failed · 1 review

| Change | Verdict | oasdiff rules | Client errors | JSON witness | Watched field |
|---|---|---|---|---|---|
| unchanged | pass | — | — | — | — |
| description | pass | — | — | — | — |
| optional-input | pass | — | — | — | — |
| allow-jpy | pass | — | — | — | — |
| lower-input-min | pass | — | — | — | — |
| extra-output | pass | — | — | — | — |
| narrow-output | pass | — | — | — | — |
| optional-query | pass | — | — | — | — |
| required-query | block | new-required-request-parameter | TS2741 | — | — |
| require-note | block | request-property-became-required | TS2741 | candidate-rejects-request | — |
| reject-usd | block | request-property-enum-value-removed | TS2322 | candidate-rejects-request | — |
| raise-input-min | block | request-property-min-increased | — | candidate-rejects-request | — |
| shorten-note | block | request-property-max-length-decreased | — | candidate-rejects-request | — |
| request-type | block | request-property-type-changed | TS2322 | candidate-rejects-request | — |
| rename-output | block | response-required-property-removed | TS2339 | old-client-rejects-response | — |
| output-type | block | response-property-min-unset, response-property-type-changed | TS2551 | old-client-rejects-response | — |
| optional-output | block | response-property-became-optional | TS18048 | old-client-rejects-response | — |
| new-status | block | response-property-enum-value-added | TS2322 | old-client-rejects-response | — |
| negative-output | block | response-property-min-decreased | — | old-client-rejects-response | — |
| drop-get | block | api-path-removed-without-deprecation | TS2339 | — | — |
| drop-unconsumed | block | api-path-removed-without-deprecation | — | — | — |
| rename-operation | block | — | TS2339 | — | — |
| change-status | block | response-success-status-removed | TS2339 | — | — |
| change-media | block | response-media-type-removed | TS2339 | — | — |
| drop-optional-output | review | — | — | — | tracking |
| implementation-drift | block | — | — | provider-drift | — |
| invalid-ref | check-failed | validation failed | n/a | n/a | n/a |
| external-ref | check-failed | validation failed | n/a | n/a | n/a |
| invalid-document | check-failed | validation failed | n/a | n/a | n/a |
| duplicate-operation | check-failed | validation failed | n/a | n/a | n/a |
