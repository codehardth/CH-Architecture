# POC-IAM01 · Zero-configuration authentication discovery

[HTTP results](results/outcomes.md) · [Full evidence](results/evidence.json) · [Adapter](Adapter/Inspector.cs) · [CI](../../../.github/workflows/poc-iam01.yml) · [Roadmap](../../../ROADMAP.md#identity-and-access-management-track)

**ถ้าไม่มี `architecture.yaml` เราตรวจ Authentication ได้แค่ไหน?** ตัวตรวจอ่าน endpoint และการตั้งค่าที่แอป ASP.NET Core ลงทะเบียนไว้แล้ว จึงหาได้ว่าแต่ละ route ใช้ scheme ใด ตรวจ issuer, audience และอายุของ JWT หรือไม่ รวมถึงจุดที่เปิดให้เรียกโดยไม่ยืนยันตัวตน ทีมไม่ต้องเขียนรายการ endpoint หรือกำหนด convention ซ้ำ

ตัวอย่าง `GET /billing` เลือก `BillingJwt` จาก policy ของ route ส่วน `GET /orders/list` ใช้ `RealmJwt` ซึ่งเป็นค่าเริ่มต้น แม้ token จะมาจาก Keycloak realm เดียวกัน แต่ทั้งสอง API ปฏิเสธ token ของอีกฝ่าย ส่วน `GET /orders/status` มี `AllowAnonymous` ตัวตรวจจึงส่งให้ทีมทบทวนว่าตั้งใจเปิดให้เข้าถึงหรือไม่

## Use from an ASP.NET Core application

Reference [Boundary.AspNetCore.csproj](Adapter/Boundary.AspNetCore.csproj) from a .NET 10 application in this checkout. Call the adapter after mapping all routes. For example, in an integration test use the built web application before starting the server.

```csharp
using AuthenticationBoundary.AspNetCore;

// After app.MapControllers(), app.MapGroup(...) and other endpoint registrations
var report = await Inspector.InspectAsync(app);
foreach (var row in report.Endpoints)
    Console.WriteLine($"{row.Route.Endpoint} {row.Verdict}");
```

There is no policy file, route manifest, provider-specific annotation or required scheme name. The app still supplies its own authentication and authorization registrations. The adapter runs inside a trusted application. It does not start a server, issue requests, fetch JWKS or mint credentials. Resolving the app's own service and options factories can execute application code. It is a research project reference, separate from the installed product CLI.

[verify_zero.py](verify_zero.py) builds an independent app with different routes and a scheme named `Shop`. It verifies the same output in the absence of YAML and in the presence of an unrelated, malformed `architecture.yaml`. It also checks that the adapter creates no policy file.

## How to interpret a report

| Verdict | Meaning |
|---|---|
| Configured | The inspected configuration meets the built-in checks for a supported JWT handler. Verify runtime behavior and the intended trust boundary separately. |
| Review | The route is public, unguarded, ambiguous or outside the supported model, or the app replaces a service that enforces the policy. The application owner decides whether the behavior is intended. |
| Block | A supported JWT configuration omits a required check, such as audience or lifetime validation. This is a finding in the report. The adapter makes no edits to the pipeline. |
| CheckFailed | A missing named policy, missing scheme or invalid options prevented a reliable check. |

[DISC02](../../discovery/poc-disc02/README.md) reads MVC and Minimal API metadata, including inherited rules, fallback and anonymous overrides. The adapter combines supported declarations with the application policy provider, then selects policy schemes or the default **authenticate** scheme. The challenge scheme may differ. The [pure Core](Core/Boundary.cs) separates the signed-token requirement from the additional signing-key validation flag. It checks issuer and audience sources, lifetime and expiration settings. Clock skew above the framework default of five minutes requires review. Metadata configuration is inspected without contacting the authority. A custom HTTP handler or metadata manager requires review because it can accept any certificate.

A policy only protects a route while the framework services apply it. A common development shortcut registers an `IAuthorizationHandler` that approves every requirement. In [Bypasses.cs](Bypasses.cs), seven such registrations let a request without a token through a route whose policy and JWT settings looked complete. The [adapter](Adapter/Replacements.cs) now reports them:

| Code | What the app registers |
|---|---|
| BroadAuthorizationHandler | A handler that receives every requirement, including the one that rejects anonymous callers. A handler derived from `AuthorizationHandler<T>` for an application requirement is not reported. |
| ReplacedSecurityService | Its own authentication service, scheme provider, policy evaluator, authorization service or result handler. |
| UnresolvedSecurityService | A security service that could not be created for inspection. |

A lambda handler, a health check or a route open to every method does not affect authentication, so the adapter leaves those DISC02 notes out. Two framework defaults still return Review. `ValidateIssuerSigningKey` is false unless the app sets it, and `[Authorize(Roles = "...")]` has no separate identity requirement. In a separate local run, both apps still rejected requests without a token and tokens with an untrusted signature.

[Controls](Controls.cs) include missing policies, a missing scheme, forwarding, custom events, cookie authentication, multiple schemes, missing audience, empty inventories and mixed findings. Tests of disabled validation flags mutate a copy of the observations. They do not apply those settings to a running service.

## Runtime evidence

The [sample](Sample.cs) runs routing, authentication, authorization and endpoints in memory. The independent [test oracle](Experiment.cs) checks six routes with fallback off and on. Eleven request variants give **132 HTTP checks**. The [synthetic tokens](Tokens.cs) are short-lived and signed using process-local test keys. The matrix includes missing or unrelated audiences, a different issuer, expired and future tokens, missing expiry and an untrusted signing key.

- Without a token, `GET /info` changed from 200 to 401 when fallback was enabled. The explicit anonymous override remained accessible in both runs.
- On `GET /audit`, a valid orders token without the staff claim received 403. Missing or invalid credentials received 401.
- In the separate [Keycloak test](verify_keycloak.py), two service accounts receive tokens from one disposable Keycloak 26.8.4 realm. The script adapts the [DISC03 fixture](../../discovery/poc-disc03/fixtures/realm.json) in a temporary directory, enables the billing target and gives the second account its own audience mapper. It passes the local issuer, public JWKS and tokens through a pipe. The test binds only to loopback and removes the temporary server files on exit.

| Local Keycloak check | No token | Orders token | Billing token |
|---|---:|---:|---:|
| GET /orders/list | 401 | 200 | 401 |
| GET /billing | 401 | 401 | 200 |

## Reproduce

Run from `research/iam/poc-iam01` with the [pinned SDK](global.json). The no-argument command prints the sample's report with fallback enabled. It does not enforce a CI gate. The verification command checks all expected outcomes, including intentional review and block cases.

```bash
dotnet restore Iam01.csproj
dotnet build Iam01.csproj -c Release --no-restore
dotnet run -c Release --no-build
dotnet run -c Release --no-build -- --check
python3 verify_zero.py
python3 verify_keycloak.py
```

The two scripts use Python 3.12. The Keycloak run needs Java 21 and curl on Linux. It checks the archive digest and also accepts a cached distribution tarball as its only argument. Use `--write` in place of `--check` to refresh synthetic snapshots after reviewing a fixture change. Reports contain route templates and scheme names. Keep real app inventories private. The checked-in snapshots contain no tokens, key material, issuer URLs or audience values.

## Limits

The reported settings cannot establish which issuer, audience or anonymous exceptions an organization intended. A configured metadata source gives no evidence of availability or key rotation. The Keycloak test uses a one-time snapshot of its signing keys. Only the fixture requests test middleware execution. The inspector does not verify middleware placement, custom middleware, a replaced `Backchannel` client, arbitrary policy providers or effective permissions. A typed authorization handler can still approve requirements of other types in its own code, and the adapter does not read that code. [IAM02](../../../ROADMAP.md#identity-and-access-management-track) covers authorization expectations.

[ASP.NET Core JWT bearer authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0) · [Scheme selection](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/authorize-with-a-specific-scheme?view=aspnetcore-10.0) · [Keycloak OIDC endpoints](https://www.keycloak.org/securing-apps/oidc-layers)
