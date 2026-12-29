# IAM10 · Live token decisions

[Method](../README.md) · [Evidence](evidence.json)

| Caller | Route | Contract | HTTP | Calls | Finding |
|---|---|---|---|---|---|
| signed | read | 403 | 403 | 0 | Aligned |
| signed | write | 403 | 403 | 0 | Aligned |
| reader | read | 200 | 200 | 1 | Aligned |
| reader | write | 403 | 403 | 0 | Aligned |
| writer | read | 403 | 403 | 0 | Aligned |
| writer | write | 200 | 200 | 1 | Aligned |
| approver | read | 403 | 403 | 0 | Aligned |
| approver | write | 403 | 403 | 0 | Aligned |
| south | read | 403 | 403 | 0 | Aligned |
| south | write | 403 | 403 | 0 | Aligned |
| missing | read | 403 | 403 | 0 | Aligned |
| missing | write | 403 | 403 | 0 | Aligned |
| invalid | read | 403 | 403 | 0 | Aligned |
| invalid | write | 403 | 403 | 0 | Aligned |
| other | read | 401 | 401 | 0 | Aligned |
| other | write | 401 | 401 | 0 | Aligned |
| alias | read | 403 | 403 | 0 | Aligned |
| alias | write | 403 | 403 | 0 | Aligned |
| portal | read | 200 | 200 | 1 | Aligned |
| portal | write | 403 | 403 | 0 | Aligned |
| absent | read | 401 | 401 | 0 | Aligned |
| absent | write | 401 | 401 | 0 | Aligned |
| reader | login | 403 | 200 | 1 | Excess |
| signed | login | 403 | 200 | 1 | Excess |
