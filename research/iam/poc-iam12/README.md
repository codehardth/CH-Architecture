# POC-IAM12 · Identity provider abstraction

[Comparison](results/outcomes.md) · [Receipts](results/evidence.json) · [Provider](SecondProvider.cs) · [Comparison rule](Parity.cs) · [Run](../policy-lab/README.md)

**เปลี่ยน IdP แล้วสิทธิ์เปลี่ยนไหม** ตัวอย่างนี้ตรวจผลคำขอเดียวกันที่ API โดยแต่ละฝั่งออก token ของตัวเอง หากอีกฝั่งไม่มีข้อมูลแผนกที่จำเป็น API ต้องปฏิเสธ และทีมต้องทบทวนการย้าย policy

The API selects a validation scheme per test route. Each scheme trusts its own issuer and signing keys. The [adapter](../poc-iam10/Runtime.cs) translates claims only after JWT validation. These names describe two configured installations.

| Policy input | Keycloak | OpenIddict |
|---|---|---|
| Action grants | `permission` | Space-separated `scope` |
| Employee | `employee` | `employee_id` |
| Tenant | `tenant` | `org` |
| Department | `department` | `unit` |
| Limit in minor units | `limit_minor` | `cap` |

A pair counts as equivalent only when the Keycloak response meets the contract and both receipts match in status, challenge, reason and handler count. Twenty read/write pairs (including absent credentials) and 21 approval pairs must match. Two controls probe the comparison itself.

* **Review** — an installation without the department mapping denies an otherwise valid approval. The missing capability requires review even though the API fails closed.
* **Excess** — a second registration grants a reader write access. The comparator must detect the unexpected HTTP 200.

Additional assertions reject a shared baseline error, an unsupported allow, a lost grant and an equal status with a different reason. The harness declares which installation lacks a capability. The rule does not discover it from a token. The live run also sends each provider's reader token to the other validation scheme and expects two challenges with no handler execution. The comparison covers client credentials. Browser parity, production provider defaults, key rotation and migration of real identities remain untested. OpenIddict uses an ephemeral EF store and generated keys. The fixture assigns scopes at issuance.
