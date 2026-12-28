# POC-DISC02 · ASP.NET Core endpoint discovery

[Observed results](results/outcomes.md) · [Request evidence](results/evidence.json) · [DISC01 graph](results/graph.json) · [CI](../../../.github/workflows/poc-disc02.yml)

**ถ้าไม่พบ `[Authorize]` เราสรุปได้ไหมว่าใครก็เรียก API ได้?** ในแอปตัวอย่าง คำตอบขึ้นกับ fallback policy ด้วย เมื่อเปิด fallback ที่ต้องการ claim ชื่อ `fallback` คำขอที่ไม่ได้ล็อกอินบน `GET /info` เปลี่ยนจาก `200` เป็น `401` ส่วนผู้ที่ล็อกอินแต่ไม่มี claim นี้ได้รับ `403` ทั้งที่โค้ดประกาศ route เหมือนเดิม

อีกด้านหนึ่ง `GET /api/orders/status` สืบทอดทั้ง `tenant` และ `read` จากกลุ่ม แต่มี `AllowAnonymous` ด้วย ผู้ที่ไม่ได้ล็อกอินจึงได้รับ `200` ทั้งสองรอบ การตรวจที่ดูเพียงชื่อ policy บน endpoint จะพลาดความแตกต่างทั้งสองแบบนี้

## Experiment

Can we discover MVC and Minimal API routes without maintaining a second route list in YAML, then distinguish declared policy evidence from observed access?

[AppRoutes.cs](AppRoutes.cs) contains ordinary ASP.NET Core registrations and attributes. There are no discovery annotations. The fixture uses attribute-routed MVC controllers, nested route groups, constrained parameters, multiple verbs on one handler and separate handlers for GET and POST on one path.

```mermaid
flowchart TD
    A["Sample app"] --> B["EndpointDataSource"]
    B --> D["Route and authorization metadata"]
    S["Fixture source"] --> L["Resolve declaration lines"]
    D --> L
    L --> G["DISC01 graph"]
    D --> P["Trace policy selection"]
    A --> M["Run the middleware"]
    P --> E["Request evidence"]
    M --> E
    E --> C["Compare with test expectations"]
```

- [EndpointReader](EndpointReader.cs) enumerates the final inbound endpoint table and expands each HTTP method. It reads controller descriptors or Minimal API method metadata, ordered authorization inputs and the anonymous marker. A tracing provider delegates lookups to the app via `AuthorizationPolicy.CombineAsync`. The [Core](Core/Inventory.cs) classifies these observations and flags information the projection cannot represent. CH.Purity checks this project at build time.
- [FixtureSource](FixtureSource.cs) uses the SDK's Roslyn parser to distinguish group, endpoint, controller and action declarations in this example. It checks their templates, methods and ordered policies against the runtime table. The reader itself requires no source parser. Missing or inconsistent source evidence stops the fixture export.
- [Projection](Projection.cs) writes a [DISC01](../poc-disc01/README.md) document with only `AspNetCore` in its expected provider list. A bare route retains `NoAuthorizationMetadata`. The graph records declarations, including policies on anonymous endpoints. An endpoint with an open issue is left out and named, and the source becomes `Partial`, which DISC01 reports as `Review`. The paired report records the policy selected in each configuration.
- [Harness](Harness.cs) runs real routing, authentication, authorization, MVC and Minimal API middleware on fresh in-memory HTTP contexts. A fixture scheme supplies the principal. It checks the selected route and whether processing continued past authorization. No network listener or external account is involved.

## Findings

The harness found 13 method and template pairs, five MVC and eight Minimal API. Each configuration received one anonymous caller and all 16 authenticated subsets of the `tenant`, `read`, `write` and `fallback` claims. The default policy requires an authenticated caller. The two runs differ only in whether the fallback claim is required.

**All 442 HTTP statuses matched the independent [test expectations](Checks.cs).** The route list in that test is a regression oracle and never supplies input to discovery. The declaration graph was byte-identical even with reversed input order. Enabling fallback changed 18 responses, nine each on `GET /info` and `GET /api/profile/info`. On `GET /ping` the provider selected the fallback policy, yet anonymous access still succeeded.

Some routes behave differently from their authorization metadata. The controls compare these with real requests.

| Pattern | Response | What the reader reports |
|---|---|---|
| `.ShortCircuit()` with fallback on | An anonymous caller received `200`, because the authorization middleware never ran | `ShortCircuit`, with no selected policy |
| Global MVC `AuthorizeFilter` | `401` and `403` on a route with no authorization metadata | `AuthorizationFilter`, with no selected policy |
| Custom MVC authorization filter | `403` for every caller | `AuthorizationFilter`, with no selected policy |
| Minimal API endpoint filter | `401` for every caller | Nothing. The final endpoint table does not expose these filters |

In [evidence.json](results/evidence.json), each status array follows the top-level profile order. Each declaration line points into [AppRoutes.cs](AppRoutes.cs). A policy setting line identifies the configured default or fallback. Named policies are recorded at the sites that apply them. The graph and report are intended to be read together. For future IAM checks, keep the configuration and observed results alongside the route inventory.

## Reproduce

From `research/discovery/poc-disc02` in a full checkout with the [pinned .NET SDK](global.json), run the following commands.

```bash
dotnet restore Disc02.csproj
dotnet build Disc02.csproj -c Release --no-restore
dotnet run -c Release --no-build -- --check
cd ../poc-disc01
dotnet run -c Release -- --inspect ../poc-disc02/results/graph.json
```

`--check` validates the requests, [23 controls](Controls.cs), graph round trip and checked-in results. Use `--write` from the DISC02 directory to refresh snapshots after reviewing the fixture changes. Both modes run the same checks before saving.

## Limits

- The source resolver supports the literal routes, named methods, simple group chains and controller attributes in this fixture. It does not generally recover provenance from arbitrary C# or deployment binaries.
- Unknown policy references, missing handlers, unconstrained verbs, duplicate route shapes, inline policies, role lists, scheme declarations, custom requirements, short-circuited routes, MVC authorization filters and host constraints need review. So do lambda and local function handlers, whose compiler-generated names shift when another one is added. The export leaves these endpoints out and marks the source `Partial`.
- The reader cannot see Minimal API endpoint filters, checks inside a handler or middleware that answers before routing reaches an endpoint. `NoAuthorizationMetadata` therefore does not prove that a route is open. The short-circuit marker is internal to ASP.NET Core and matched by type name. A control maps a real route to catch a rename.
- Duplicate detection is conservative and does not prove routing precedence or resolve every overlapping constraint.
- The HTTP comparison covers the example's configured middleware and synthetic principals. It does not validate JWTs, Keycloak configuration, resource ownership or a deployed application. No messaging service or identity provider is required. The product CLI is unchanged. [DISC03 and IAM](../../../ROADMAP.md#research-sequence) cover the next questions.
