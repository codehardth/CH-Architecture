# Database boundaries · RDBMS and NoSQL

[TypeScript probes](cases.yaml) · [Policy](architecture.yaml) · [Per-case evidence](results/evidence.json) · [C# probes](dotnet/Orders.cs)

**ข้อสรุป** Core รับข้อมูลที่โหลดเสร็จแล้วและส่งคืนผลตัดสินใจ ส่วน Shell เรียก Infrastructure เพื่ออ่านและเขียนจริง การส่ง repository ให้ Core ยังเปิดทางให้เกิด I/O แม้ type จะเป็น interface ส่วนการตรวจ schema, migration และสิทธิ์ต้องใช้หลักฐานจากฐานข้อมูลเพิ่ม

## What was actually tested

The Node probes are separate from frontend scores. Only package types are imported. The scanner reads the resolved declaration package and method name. A call named query on a local arithmetic object is a negative control. A port without an implementation remains unresolved.

| Input visible to Core | CH result | Evidence |
|---|---|---|
| PostgreSQL pool or client | 3 block | SELECT, parametrized INSERT, SELECT through an imported helper, all typed with @types/pg |
| MongoDB collection | 2 block | findOne and insertOne from mongodb |
| Redis client | 2 block | get and set signatures in @redis/client |
| SQL and parameter object, Mongo-style filter, local query function | 3 pass | No driver call |
| Repository interface | 1 review | No concrete implementation |

A SELECT can return different data on successive reads. Database reads therefore belong in Shell even when the service account cannot write. A SQL string passing a purity check says nothing about whether that string is safe, valid or allowed at a particular layer. Prefer returning a domain request such as `LoadOrder(id)` and constructing SQL in Infrastructure.

## Optional C# cross-check

From this directory with Python 3.12, PyYAML 6.0.3 and SDK 11.0.101 installed, run the following.

```bash
python3 dotnet/check.py
```

The script uses the existing [POC-05 scanner](../poc-05/scan.py) with this folder's [probe policy](dotnet/policy.yaml). The intentionally blocked scan must return 1. The wrapper returns 0 only for the expected four decisions and two named FC012 diagnostics. `DbCommand.ExecuteScalar` and `ExecuteNonQuery` block, `IStore.Read` requires review and returning a string passes. These checks require no database. The [C# rule](../poc-03/Purity/CoreAnalyzer.cs) covers System.Data and Microsoft.EntityFrameworkCore. Driver-specific packages outside these namespaces may only yield review. No .NET MongoDB or Redis driver was tested.

## Proposed next checks beyond call sites

Keep ownership and compatibility independent of FC012. A pure change can still violate a data contract. A service can also be permitted to query its own tables and forbidden to touch another service's tables. The following are proposed tests, outside this POC.

| Boundary | Evidence to compare | Example failure |
|---|---|---|
| PostgreSQL | Migrations and catalog snapshots, [constraints](https://www.postgresql.org/docs/current/ddl-constraints.html), [role grants](https://www.postgresql.org/docs/current/ddl-priv.html), queries from current and previous consumers | A column is dropped while an old reader still selects it, or a service role gains UPDATE outside its schema |
| MongoDB | [Collection validator](https://www.mongodb.com/docs/manual/core/schema-validation/), validation action and level, sampled legacy documents and new writes | Mandatory orderId rejects a write from the previous application version |
| Redis | Declared owners, [command and key ACLs](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/), encoding versions and cache expiry policy | A writer can set a key outside its prefix or a cache entry outlives its declared TTL |

An integration suite could start isolated stores, apply migrations, load synthetic old and new records, exercise permitted and forbidden actions as service roles, and compare results to a reviewed manifest. Production data and credentials are unnecessary. No such integration, SQL parsing, schema diff, tenant isolation, transaction or permission test was run here.
