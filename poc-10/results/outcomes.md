# POC-10 · Browser RPC compatibility

[Protocol](../README.md) · [Evidence](evidence.json) · [Cases](../cases.yaml)

Each Buf column counts findings. Client columns count TypeScript diagnostics. Missing capabilities are checked even on newly added RPCs. Invalid proposals stop before generation.

| Change | WIRE | WIRE_JSON | FILE | Connect | gRPC-Web | Unsupported RPCs | Verdict |
|---|---:|---:|---:|---:|---:|---|---|
| unchanged | 0 | 0 | 0 | 0 | 0 | — | pass |
| add-input | 0 | 0 | 0 | 0 | 0 | — | pass |
| add-output | 0 | 0 | 0 | 0 | 0 | — | pass |
| add-unary | 0 | 0 | 0 | 0 | 0 | — | pass |
| add-server | 0 | 0 | 0 | 0 | 0 | — | pass |
| add-client | 0 | 0 | 0 | 0 | 0 | Orders.Upload | block |
| add-bidi | 0 | 0 | 0 | 0 | 0 | Orders.Chat | block |
| rename-get | 0 | 0 | 1 | 1 | 1 | — | block |
| remove-watch | 0 | 0 | 1 | 1 | 2 | — | block |
| get-to-stream | 1 | 1 | 1 | 1 | 1 | — | block |
| watch-to-unary | 1 | 1 | 1 | 1 | 2 | — | block |
| get-to-upload | 1 | 1 | 1 | 1 | 1 | Orders.Get | block |
| watch-to-bidi | 1 | 1 | 1 | 1 | 2 | Orders.Watch | block |
| rename-input | 0 | 2 | 2 | 1 | 1 | — | block |
| rename-title | 0 | 2 | 2 | 2 | 2 | — | block |
| renumber-title | 1 | 2 | 1 | 0 | 0 | — | block |
| delete-unused | 1 | 2 | 1 | 0 | 0 | — | block |
| change-unused | 1 | 1 | 1 | 0 | 0 | — | block |
| widen-limit | 0 | 1 | 1 | 2 | 0 | — | block |
| rename-unused-json-stable | 0 | 1 | 1 | 0 | 0 | — | block |
| reserve-unused | 0 | 0 | 1 | 0 | 0 | — | review |
| change-package | 1 | 1 | 1 | 0 | 0 | — | block |
| delete-unread-rpc | 0 | 0 | 1 | 0 | 0 | — | block |
| rename-unread-rpc | 0 | 0 | 1 | 0 | 0 | — | block |
| delete-other-service | 0 | 0 | 1 | 0 | 0 | — | block |
| add-service | 0 | 0 | 0 | 0 | 0 | — | pass |
| add-service-upload | 0 | 0 | 0 | 0 | 0 | Files.Upload | block |
| duplicate-number | — | — | — | — | — | — | check-failed |
| unresolved-type | — | — | — | — | — | — | check-failed |

## Transport probes

| RPC | Connect protocol | gRPC-Web protocol via Connect-ES | gRPC-Web text stub |
|---|---|---|---|
| Get | fetch | fetch | generated |
| Watch | fetch | fetch | generated |
| Upload | WebSocket | rejected | absent |
| Chat | WebSocket | rejected | absent |
