# IAM03 · Keycloak service accounts

[Method](../README.md) · [Recorded observations](evidence.json)

| Case | Intended | Validated permission | Nested roles | Finding |
|---|---|---|---|---|
| empty | — | — | — | Aligned |
| read | order.read | order.read | — | Aligned |
| write | order.write | order.write | — | Aligned |
| both | order.read, order.write | order.read, order.write | — | Aligned |
| editor | order.read, order.write | order.read, order.write | — | Aligned |
| supervisor | order.read, order.write | order.read, order.write | — | Aligned |
| narrow | order.read | order.read | — | Aligned |
| composite-scope | order.write | order.write | — | Aligned |
| realm-only | — | — | — | Aligned |
| billing-only | — | — | — | Aligned |
| nested | order.read | — | order.read | Missing |
| disabled | order.write | — | — | Missing |
| wrong-source | — | order.read | — | Excess |
| wrong-audience | — | — | — | Rejected |
