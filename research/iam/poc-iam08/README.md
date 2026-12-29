# POC-IAM08 · OAuth and OIDC client registration

[Results](results/outcomes.md) · [Redacted registrations](results/registrations.json) · [Rules](Registration.cs) · [Reproduction](../policy-lab/README.md)

**ตั้งค่า client ตามวิธีที่ใช้งาน** ตัวอย่างนี้ใช้ browser สำหรับ authorization code พร้อม S256 และแยก service account ที่ใช้ client credentials ออกจาก browser

The adapter reads the ten synthetic registrations submitted to the issuer before credentials are generated. It derives the profile from client type and enabled flows. Sixteen further variants change one or more fields in memory. Only the fixture callback is trusted. The example contract requires S256 for interactive clients and rejects mixed grants, password grants, implicit flow and callback lists on machine clients. It also blocks the device, CIBA, token exchange and JWT authorization grants, which Keycloak stores as client attributes. A secret, a signed JWT or an X.509 certificate counts as client authentication. Missing inventory fields and disabled clients remain visible for review. A confidential web client is a static control only.

[The live driver](../policy-lab/live.py) separately exercises a browser code exchange with a fresh verifier, the same exchange with a wrong verifier, a missing and a `plain` challenge, an unlisted callback and a missing machine secret. For the missing secret the pinned server returns HTTP 401 with `unauthorized_client` and no access token. The callback URL is inspected locally and never fetched. The portal access token is then used by IAM10. The checks cover the declared fixture contract. They do not model every OAuth deployment, effective realm defaults or global client policies. Web origins and `fullScopeAllowed` are not inspected.
