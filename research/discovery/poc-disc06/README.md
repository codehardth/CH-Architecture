# POC-DISC06 · Convention and exception resolution

[Results](results/outcomes.md) · [Decision traces](results/evidence.json) · [HTTP rules](http.yaml) · [Messaging rules](messaging.yaml) · [CI](../../../.github/workflows/poc-disc06.yml)

**ถ้าเปลี่ยน handler แต่ชื่อ queue ยังเหมือนเดิม ข้อยกเว้นเดิมควรติดไปด้วยไหม?** ในชุดทดลอง `Shop.StockHandler` ได้รับอนุญาตให้ใช้ `inline` ชั่วคราว เมื่อเปลี่ยนเป็น `Shop.ReplacementHandler` ที่คิว `stock` เดิม ตัวตรวจพบว่า worker ใหม่ยังขาด durable inbox จึงให้ `Block` และรายงานข้อยกเว้นเก่าเป็น `Unused`

เมื่อ worker เดิมย้ายไปใช้ durable inbox และมีหลักฐานจาก PostgreSQL แล้ว ตัว worker ผ่านกฎ แต่ข้อยกเว้นที่ยังค้างอยู่ทำให้ภาพรวมเป็น `Review` ทีมจึงรู้ว่าควรนำรายการนี้ออก

## Start without YAML

The executable reads one snapshot from stdin. Without `--policy` it runs the built-in checks from [IAM02](../../iam/poc-iam02/README.md) or [DISC05](../poc-disc05/README.md). It never searches for a configuration file. HTTP reports observed restrictions and missing or uncertain protection. Messaging checks delivery evidence and retains unknown processing modes. A default Pass applies only to what the adapter measured. It does not establish a business permission or require an inbox.

From `research/discovery/poc-disc06` use the [pinned SDK](global.json) and Python 3.12. No credentials or running services are required.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 verify_cli.py
```

The following commands take the first recorded Wolverine deployment and apply the same rules on the last valid day and the next day. The last command returns exit 1.

```bash
sample=$(mktemp)
python3 -c 'import json; print(json.dumps(json.load(open("../poc-disc05/results/evidence.json"))[0]))' > "$sample"
dotnet run -c Release --no-build -- --mq < "$sample"
dotnet run -c Release --no-build -- --mq --policy messaging.yaml --as-of 2027-03-31 < "$sample"
dotnet run -c Release --no-build -- --mq --policy messaging.yaml --as-of 2027-04-01 < "$sample"
```

For HTTP, supply the service label and one IAM02 snapshot with `endpoints` and `issues`. The example uses the middle IAM02 run. POST allows a reader through, so the explicit policy returns exit 1.

```bash
python3 -c 'import json; rows=json.load(open("../../iam/poc-iam02/results/evidence.json"))["runs"][1]["rows"]; print(json.dumps(dict(endpoints=[r["route"] for r in rows], issues=[])))' |
  dotnet run -c Release --no-build -- --http shop --policy http.yaml --as-of 2027-03-31
```

The CLI returns JSON with input pointers, matching and selected rule IDs, the decision before an exception, the effective decision and exception status. Look up IDs in the supplied policy for owners and reasons. The CLI omits raw paths, claims, handler names, owners and reasons. Use non-sensitive rule IDs. The synthetic [traces](results/evidence.json) also include subject names and resolved requirements for human review.

## How a requirement wins

```mermaid
flowchart TD
    A["IAM02 or DISC05 observations"] --> B["Built-in evidence checks"]
    B --> C{"Applicable conventions?"}
    C -->|"None"| D["Keep default"]
    C -->|"One or more"| E["Keep most specific scopes"]
    E --> F{"One resolved requirement?"}
    F -->|"Yes"| G["Compare with evidence"]
    F -->|"Conflict or unknown"| H["Review and retain findings"]
    G --> I["Check exact exception"]
    D --> I
    I --> J["Report before and after"]
    H --> J
    K["Audit every exception"] --> J
```

1. A convention matches every dimension it specifies. HTTP uses an exact method, an optional service and a literal path prefix, defaulting to `/api`. Prefixes end on segment boundaries. Messaging can narrow by engine, service, contract or queue. Matching is ordinal and case-sensitive.

   Two kinds of route concern a rule without matching it. An endpoint mapped without a method, which IAM02 records as `*`, also answers the rule's method. A path such as `/api/Orders`, which `[controller]` produces, reaches the same ASP.NET Core endpoint as `/api/orders`. Neither may keep a clean default. They return `UnboundedMethod` or `PathCaseDiffers` for review until the endpoint states its methods or the rule uses the recorded path.
2. A matching rule displaces a broader one only if its scope is a strict subset. A rule for service `shop` and a rule for prefix `/api/orders` can overlap without either containing the other. A rule specifying both can settle that overlap.
3. Equal resolved values coalesce and retain all winning IDs. Incompatible values yield `AmbiguousConvention`. An unresolved placeholder yields `UnresolvedResource`. Both require review. File order and exception declarations cannot settle a tie.
4. HTTP supports a literal permission or `{resource}.action`. The resource is the first literal segment after `/api/`. There is no automatic singularization or case change, and a longer prefix does not move that segment. A rule for `/api/v1` therefore needs a literal permission, because `{resource}` would resolve to `v1`. [http.yaml](http.yaml) explicitly maps the orders prefix to `order.read` and `order.write`. A role or one of several permission alternatives cannot prove a required permission.
5. Messaging supports `inline`, `buffered` and `durable-inbox`. A durable inbox requires the endpoint mode and a confirmed inbox row. A durable RabbitMQ queue or PostgreSQL storage alone cannot satisfy it. Unknown processing remains Review. [messaging.yaml](messaging.yaml) covers all inventory listeners with one convention.

## Exceptions and expiry

Every entry needs a unique ID, a rule ID, an exact target, an allowed state, owner, reason and inclusive UTC expiry. The shell reads the clock once unless a replay date is supplied. The [Core](Core/Resolver.cs) receives the date as data. Rule and exception IDs share one namespace.

| Kind | Required identity | What can be accepted |
|---|---|---|
| HTTP | Service, method, exact route template | Explicit anonymous access for the sole winning rule or `default-http` |
| Messaging | Engine, service, contract, queue, concrete handler | The stated inline or buffered mode for a durable-inbox rule |

An exception applies only to the named rule and observed deviation. A sibling route, a new handler, a broker discrepancy, or a failing authentication check cannot inherit it. A messaging exception is scoped to the consumer. Publisher, exchange and queue durability lie outside that identity. The same approval can therefore still apply after a publisher change. Use [DISC05](../poc-disc05/README.md) to compare those changes separately.

A route template is compared as text, so `/`, `{id?}`, `{**slug}` and `{id:range(1,5)}` are accepted and never act as patterns. The method `*` names only an endpoint recorded with `*`. An exception does not apply while a rule concerns its target without matching it. A claims transformation adds an application-wide issue to every IAM02 route. It does not hide an anonymous route from a rule or cancel its exact exception.

An unused or mismatched entry requires review. An expired entry blocks the supplied policy even if its target has disappeared. Approval metadata records a declaration. This study cannot verify the owner's authority and sets no maximum lifetime for an exception. The examples use synthetic teams and dates.

| Exit | Meaning |
|---|---|
| 0 | Pass within scope, including any exact, current exceptions |
| 1 | Block for a proven difference or expired exception |
| 2 | CheckFailed for invalid input, duplicate identities or an upstream check failure |
| 3 | Review for missing evidence, conflicting expectations or stale rules |

The overall decision keeps the most severe result across targets, exception audits and source issues. CheckFailed outranks Block, then Review, then Pass. A decision before an exception remains available even when the effective result changes.

## Experiment boundaries

[Experiment.cs](Experiment.cs) replays 27 method and path observations from three [IAM02 runs](../../iam/poc-iam02/results/evidence.json) and 19 listener observations from 17 [DISC05 deployments](../poc-disc05/results/evidence.json). Each deployment is evaluated separately. IAM02's saved decisions and HTTP statuses serve as comparison data only. The adapter supplies the fixture service label `shop`. Each snapshot is checked with defaults, with conventions, on the last valid exception day and on the following day. `--write` regenerates the synthetic reports after the assertions pass.

[Process tests](verify_cli.py) exercise the command in isolated directories, permute competing rules, mutate scope and evidence, and validate source pointers. A route outside every rule keeps its built-in result even when a policy is supplied, so a clean report does not show that the policy covers every route. This study reuses recorded observations. It does not rerun the upstream servers, join the two domains, or change the installed CLI or its policy schema.
