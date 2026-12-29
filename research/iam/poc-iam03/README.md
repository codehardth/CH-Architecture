# POC-IAM03 · Keycloak configuration and role mapping

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Cases](fixtures/cases.json)

**role ที่ชื่อเหมือนกันให้สิทธิ์เดียวกันหรือไม่?** ทดลองแยกสิทธิ์ที่ตั้งใจให้แต่ละบัญชีออกจากค่าที่ mapper สร้าง แล้วเปรียบเทียบทั้งสองส่วนกับ access token จาก Keycloak จริง ตัวอย่าง `wrong-source` ตั้งใจใช้ mapper ของ billing กับ API ของ orders เพื่อดูว่าการตรวจแค่ชื่อ claim จะพลาดอะไร

The projected and observed grants agreed for all 14 accounts. Ten aligned with intent. Two lost a permission (nested path and disabled access-token mapper), one exposed a billing role under the orders permission name, and the API rejected one wrong audience. The supervisor inherited both permissions through editor. Scoping editor to read retained only read.

## Three independent checks

1. The test owner supplies the intended permissions in each case. A finding other than Aligned must be explicit. The generator never uses intent or finding to configure Keycloak.
2. [The launcher](live.py) specializes the [DISC03 example](../../discovery/poc-disc03/fixtures/realm.json) with one confidential client per service account. It enables billing and installs direct audience and client-role mappers cloned from the fixture. Both namespaces and the realm allow the homonymous read role in scope. [DISC03's reader](../../discovery/poc-disc03/RealmReader.cs) consumes the import before generated secrets are added. [Projection](Core/Projection.cs) expands the assigned and scoped composite graphs separately, intersects scoped identities, and models the selected mapper and audience.
3. A disposable Keycloak issues client-credentials tokens. [The validator](Session.cs) checks RS256 signatures against local JWKS, issuer, API audience, lifetime and the authorized client. The run compares projected claims with the verified flat and nested claims, then compares the flat grants with intent. Keycloak only issues tokens that pass these checks. [Token controls](TokenControls.cs) therefore sign their own with a throwaway key and change the signature, issuer, audience, lifetime, algorithm or client one at a time. Rejected tokens supply no usable claims. [DISC07](../../discovery/poc-disc07/README.md) matches the two API requirements against the flat grants. The accessible list is a prediction for these requirements. IAM04 exercises actual entry points.

The experiment covers restricted scopes, two direct mappers per probe, a fixed role vocabulary and direct service-account assignments. It excludes groups, user consent, optional scopes, custom scripts, refresh and arbitrary exports. A projection mismatch fails the run. This test launcher supplies both the token and its verification context, so it must only be used with its own isolated fixture.

## Run here

Use the pinned .NET SDK, Python 3.12, Java 21 and curl. No YAML, Docker or existing realm needed.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
python3 live.py --offline
python3 live.py
```

Offline replay reruns the token controls, then projection and matching against the saved observations. Live mode verifies a new set of tokens against the same evidence. The launcher uses the [IAM01 distribution pin](../poc-iam01/verify_keycloak.py) for Keycloak 26.8.4. Supply `--archive /absolute/path/to/keycloak.tar.gz` for a local copy. The server binds to loopback in a private temporary directory. Tokens travel over stdin. Reports contain only synthetic case labels, permission names, outcomes and endpoint names. Use `--write` on a reviewed live run to regenerate them.
