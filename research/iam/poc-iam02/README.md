# POC-IAM02 · Endpoint authorization coverage

[Results](results/outcomes.md) · [HTTP evidence](results/evidence.json) · [Optional YAML](conventions.example.yaml) · [Adapter](Adapter/Inspector.cs) · [CI](../../../.github/workflows/poc-iam02.yml)

**ถ้า policy ชื่อ `order.write` แปลว่าต้องมีสิทธิ์เขียนเสมอไหม?** ในแอปทดลอง เราใช้ชื่อเดียวกันสองครั้ง ครั้งแรกอนุญาตให้มี `order.read` หรือ `order.write` อย่างใดอย่างหนึ่ง ครั้งที่สองกำหนดให้ต้องมี `order.write` เท่านั้น คำขอสร้างคำสั่งซื้อของผู้มีสิทธิ์อ่านเปลี่ยนจาก `200` เป็น `403` ส่วนผู้มีสิทธิ์เขียนยังได้ `200`

**เริ่มได้โดยไม่ต้องมี YAML** ตัวตรวจแสดงว่าแต่ละ endpoint เปิดสาธารณะ ตรวจเพียงว่าล็อกอินแล้ว หรือมีเงื่อนไข role และ permission อะไรบ้าง หากทีมต้องการตรวจว่าสิทธิ์ตรงตามข้อกำหนดธุรกิจหรือไม่ จึงค่อยเพิ่ม convention โดยไม่ต้องเขียนรายชื่อทุก endpoint

## Use in an application

Reference [Coverage.AspNetCore.csproj](Adapter/Coverage.AspNetCore.csproj) from an ASP.NET Core 10 application in this checkout. After all endpoints are mapped, an integration test can inspect the built app without starting a server.

```csharp
using AuthorizationCoverage.AspNetCore;

var report = await Inspector.InspectAsync(app);
foreach (var row in report.Endpoints)
    Console.WriteLine($"{row.Endpoint} {row.Verdict} {row.Code}");
```

The adapter has no policy-file search path. It calls [IAM01](../poc-iam01/README.md) for authentication evidence and combines the final authorization metadata using the application's default policy provider. Inspect only trusted applications. Resolving registered services and options can execute application code. The inspector sends no requests.

To compare two sets of expectations against the same evidence, supply a document explicitly.

```csharp
using AuthorizationCoverage;
using AuthorizationCoverage.AspNetCore;

var snapshot = await Inspector.DiscoverAsync(app);
var baseline = Coverage.Evaluate(snapshot);
var rules = ConventionFile.Parse(yamlText, DateOnly.FromDateTime(DateTime.UtcNow));
var checkedRoutes = Coverage.Evaluate(snapshot, rules);
```

### What the results mean

| Evidence | Without YAML | With an expected permission |
|---|---|---|
| Explicit anonymous override | Review | Block unless an exact, current exception covers the route |
| No policy or only an authenticated identity | Review | Block |
| Permission claim with no required value | Review | Block |
| Standard role or value restriction | Restriction observed | Only a required permission value satisfies the convention |
| Restriction without an authenticated-user requirement | Review | Block for a wrong permission, otherwise Review |
| Authentication setting that needs review, or a claims transformation | Review | Block for a wrong permission, otherwise Review |
| Unknown requirement, filter, ambiguous endpoint or custom handler for claims or roles | Review | Review |
| Authentication block or missing policy | Retain the IAM01 severity | An exception cannot override it |

`Configured` in the baseline means the adapter found a supported restriction. It does not establish business intent. A `Block` is a finding in the report. The inspector does not change application behavior. When a convention covers only some routes, unmatched methods or resources receive `Review`.

An open question about identity does not hide a wrong permission. For example, `ValidateIssuerSigningKey` is false by default, so IAM01 asks for review on every protected route of an ordinary JWT app. The adapter still blocks a POST that only needs the read permission, and it marks a correct route `AuthenticationReview`. A handler for the application's own requirement affects only the routes that use that requirement.

The [Core](Core/Coverage.cs) retains separate requirements as an AND and values within one requirement as alternatives. For example, the invoices controller requires both the permission `invoices.read` and one of the roles `manager` or `auditor`. A role named `invoices.write` does not supply a `permission` claim of the same value. Two broad permission clauses may be satisfied by two different claims. The checker requires an exact, single-value permission clause before confirming an expected permission.

### Optional conventions

The [example](conventions.example.yaml) uses GET → `{resource}.read` and POST → `{resource}.write`. The first literal segment after `/api` supplies the resource. An explicit alias maps `orders` to `order`. There is no automatic singularization. Comparisons use the registered method and route template, with ordinal matching. Dynamic resource segments and unsupported paths require review.

An anonymous exception requires the exact method, path, owner, reason and inclusive expiry date. It can acknowledge only an explicit anonymous marker. An unused or mismatched approval requires review. An expired approval blocks. The fixture uses 2026-12-28 to make regression results reproducible. The demo uses the current UTC date. The reader checks the declaration and cannot establish who approved it.

This is a POC-specific YAML document. The installed CLI and its `architecture.yaml` v1 schema are unchanged. The [reader](Adapter/ConventionFile.cs) reuses the product's low-level YAML parser. An invalid explicit document fails the check. An unrelated YAML file has no effect on discovery.

## Experiment

The [fixture](Sample.cs) runs ASP.NET Core routing, JWT authentication, authorization and real handlers in memory. It includes intentionally broad policies for testing. The [oracle](Experiment.cs) checks 9 method and route pairs × 11 caller profiles × 3 runs, for 297 HTTP requests. The runs cover fallback off, fallback on, and fallback on with the write requirement corrected. All other settings remain fixed. Separate [controls](Controls.cs) cover approval expiry, duplicate mappings, alternative values, malformed rules and unsupported evidence.

The [Keycloak test](keycloak_access.py) reuses IAM01's isolated launcher with the DISC03 fixture. Two test service accounts receive the same audience and different hardcoded permission claims. This isolates API enforcement from project-specific role mapping. All 12 requests below run against tokens issued by a disposable Keycloak 26.8.4 server.

| Request | No token | Reader | Writer |
|---|---:|---:|---:|
| GET /api/orders before | 401 | 200 | 403 |
| POST /api/orders before | 401 | 200 | 200 |
| GET /api/orders after | 401 | 200 | 403 |
| POST /api/orders after | 401 | 403 | 200 |

The corrected POST now requires the intended permission. Other deliberate mismatches in the fixture remain visible. The integration test uses temporary data, loopback HTTP and an in-memory token handoff. The checked-in report contains no JWTs or signing keys.

## Reproduce

From `research/iam/poc-iam02` with the [pinned .NET SDK](global.json), run the following commands.

```bash
dotnet restore Iam02.csproj
dotnet build Iam02.csproj -c Release --no-restore
dotnet run -c Release --no-build
dotnet run -c Release --no-build -- --conventions conventions.example.yaml
dotnet run -c Release --no-build -- --check
python3 verify_zero.py
python3 keycloak_access.py
```

The first two runs print sample reports and exit 0 when evaluation completes, including expected findings. Invalid explicit configuration returns 2. The CI check asserts the full fixture outcomes, including intentional blocks. Use `--write` only to regenerate snapshots after a reviewed fixture change.

[verify_zero.py](verify_zero.py) builds a separate consumer with different routes. It checks the absence of a policy file, the presence of an unrelated malformed file, explicit invalid input and the stability of the evidence. Use Python 3.12 for the scripts. The Keycloak run also needs Java 21 and curl on Linux. A cached 26.8.4 tarball can be passed as its first argument.

## Limits

This experiment recognizes standard role requirements and exact values of the `permission` claim. A policy passed inline to `RequireAuthorization` stays unresolved. It preserves other claim checks as unknown without copying their values. It cannot establish custom handler semantics, middleware ordering in another app, ownership, tenant isolation, role-to-claim translation or a deployed system's effective access. The runtime findings apply only to the tested fixtures.

[Research sequence](../../../ROADMAP.md#research-sequence) · [ASP.NET Core policy requirements](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/policies?view=aspnetcore-10.0) · [Role checks](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/roles?view=aspnetcore-10.0)
