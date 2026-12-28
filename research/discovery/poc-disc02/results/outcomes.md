# POC-DISC02 · Endpoint discovery results

[Experiment](../README.md) · [Fixture](../AppRoutes.cs) · [DISC01 graph](graph.json) · [All HTTP results](evidence.json)

The middleware matched all 442 expected statuses across 13 method and route pairs, 17 caller profiles and two fallback settings. Enabling fallback changed 18 responses on 2 routes. The declaration graph stayed byte-identical.

Each status pair shows fallback **off → on** for the same caller. Signed means authenticated without claims. The declaration column keeps inherited rules even when anonymous access bypasses them.

| Route | Declarations | Selected with fallback on | AllowAnonymous | Anonymous caller | Signed caller |
|---|---|---|---|---|---|
| `GET /api/invoices/status` | Controller tenant | Explicit | Yes | 200 → 200 | 200 → 200 |
| `GET /api/invoices/{id:int}` | Controller tenant + Action read | Explicit | No | 401 → 401 | 403 → 403 |
| `GET /api/orders/status` | Group tenant + Group read | Explicit | Yes | 200 → 200 | 200 → 200 |
| `GET /api/orders/{id:int}` | Group tenant + Group read | Explicit | No | 401 → 401 | 403 → 403 |
| `GET /api/profile` | Action default | Default | No | 401 → 401 | 200 → 200 |
| `GET /api/profile/info` | — | Fallback | No | 200 → 401 | 200 → 403 |
| `GET /info` | — | Fallback | No | 200 → 401 | 200 → 403 |
| `GET /me` | Endpoint default | Default | No | 401 → 401 | 200 → 200 |
| `GET /ping` | — | Fallback | Yes | 200 → 200 | 200 → 200 |
| `PATCH /api/orders/batch` | Group tenant + Group read + Endpoint write | Explicit | No | 401 → 401 | 403 → 403 |
| `POST /api/invoices` | Controller tenant + Action write | Explicit | No | 401 → 401 | 403 → 403 |
| `POST /me` | Endpoint write | Explicit | No | 401 → 401 | 403 → 403 |
| `PUT /api/orders/batch` | Group tenant + Group read + Endpoint write | Explicit | No | 401 → 401 | 403 → 403 |

## Controls

| Test | Observed result |
|---|---|
| Unknown named policy on anonymous route | Review (MissingPolicy) |
| Role list | Review (Roles) |
| Scheme with no named policy | Review (Schemes) |
| Inline policy | Review (InlinePolicy) |
| Custom requirement | Review (RequirementData) |
| No HTTP method constraint | Review (UnboundedMethod) |
| No handler metadata | Review (MissingHandler) |
| Case and parameter names differ | Review (DuplicateRoute) |
| Unbounded method over a GET route | Review (DuplicateRoute) |
| Short circuit skips the fallback policy | Review (ShortCircuit), anonymous 200, signed 200 |
| Global MVC authorize filter | Review (AuthorizationFilter), anonymous 401, signed 403 |
| Custom MVC authorization filter | Review (AuthorizationFilter), anonymous 403, signed 403 |
| Endpoint filter rejects every caller | Not visible to the reader, anonymous 401, signed 401 |
| Lambda handler | Review (GeneratedHandler) |
| Route limited to one host | Review (HostConstraint) |
| Incomplete endpoints beside complete ones | Review (Partial), 13 exported and 3 named as omitted |
| Outbound-only route | Excluded from inbound inventory |
| Unnamed and named rules | Retained both inputs |
| Missing route template | Rejected |
| Reversed endpoint order | Identical inventory |
| Changed parent group policy | Rejected stale source |
| Changed controller prefix | Rejected stale source |
| Missing anonymous attribute | Rejected stale source |
