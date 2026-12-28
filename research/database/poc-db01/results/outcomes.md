# POC-DB01 · Database access and dependency checks

[Method](../README.md) · [Policy](../architecture.yaml) · [Cases](../cases.yaml) · [Diagnostics](evidence.json)

All 48 labeled outcomes matched. The results below use the normal policy. The stricter run reuses the same source bytes.

| Inspector | Block | Review | Pass |
|---|---:|---:|---:|
| dotnet | 19 | 3 | 10 |
| typescript | 9 | 1 | 6 |

## Policy control

Disallowing direct drivers in Infrastructure changed 8 adapter probes from pass to block. All other verdicts stayed fixed. The JSON records source hashes and both sets of findings for the changed probes.

## Per-case results

| Case | Layer | Decision | Rules | First finding |
|---|---|---|---|---|
| core-values | Core | pass | — | — |
| sql-description | Core | pass | — | — |
| local-query | Core | pass | — | — |
| same-name | Core | pass | — | — |
| ado-read | Core | block | DB001, DB002 | ado operation DbCommand.ExecuteScalar at Core.cs#10 |
| ado-write | Core | block | DB001, DB002 | ado operation DbCommand.ExecuteNonQuery at Core.cs#10 |
| npgsql-create | Core | block | DB001, DB002 | postgres operation NpgsqlConnection constructor at Core.cs#10 |
| npgsql-alias | Core | block | DB001, DB002 | postgres operation NpgsqlConnection.Open at Core.cs#10 |
| mongo-read | Core | block | DB001, DB002 | mongo operation IMongoCollection.FindAsync at Core.cs#10 |
| mongo-write | Core | block | DB001, DB002 | mongo operation IMongoCollection.InsertOne at Core.cs#10 |
| redis-get | Core | block | DB001, DB002 | redis operation IDatabase.StringGet at Core.cs#10 |
| redis-write | Shell | block | DB001, DB002 | redis operation IDatabase.KeyDelete at Shell.cs#10 |
| ef-save | Core | block | DB001, DB002 | ef operation DbContext.SaveChanges at Core.cs#10 |
| ef-extension | Core | block | DB001, DB001U | ef operation EntityFrameworkQueryableExtensions.ToListAsync at Core.cs#10 |
| private-helper | Core | block | DB001, DB002 | postgres operation NpgsqlConnection constructor at Core.cs#10 |
| constructor-injection | Core | block | DB002 | postgres type Npgsql.NpgsqlConnection at Core.cs#7 |
| nested-type | Core | block | DB002 | mongo type MongoDB.Driver.IMongoDatabase at Core.cs#10 |
| redis-type-only | Shell | block | DB002 | redis type StackExchange.Redis.IDatabase at Shell.cs#10 |
| unused-driver-alias | Core | block | DB002 | postgres type Npgsql.NpgsqlConnection at Core.cs#5 |
| ef-type-only | Core | block | DB002 | ef type Microsoft.EntityFrameworkCore.DbContext at Core.cs#10 |
| entity-attribute | Core | block | DB003 | Persistence attribute TableAttribute at Core.cs#7 |
| nested-entity | Core | block | DB002, DB003 | Forbidden layer Shop.Infrastructure at Core.cs#10 |
| via-adapter | Core | block | DB002 | Forbidden layer Shop.Infrastructure at Core.cs#10 |
| repository-interface | Core | review | DB001U | Unresolved dispatch IOrders.Read at Core.cs#10 |
| hidden-delegate | Core | review | DB001U | Unresolved dispatch Func.Invoke at Core.cs#10 |
| deferred-query | Core | review | DB001U | Deferred query provider at Core.cs#10 |
| shell-adapter | Shell | pass | — | — |
| infra-ado | Infrastructure | pass | — | — |
| infra-redis | Infrastructure | pass | — | — |
| infra-mongo | Infrastructure | pass | — | — |
| infra-ef | Infrastructure | pass | — | — |
| infra-pg | Infrastructure | pass | — | — |
| ts-sql-value | Core | pass | — | — |
| ts-same-name | Core | pass | — | — |
| ts-pg-read | Core | block | DB001, DB002 | postgres operation c.query at probe.ts#1 |
| ts-pg-type | Core | block | DB002 | postgres module pg at probe.ts#1 |
| ts-pg-helper | Core | block | DB001, DB002 | postgres operation p.query at probe.ts#1 |
| ts-mongo-write | Shell | block | DB001, DB002 | mongo operation c.insertOne at probe.ts#1 |
| ts-mongo-read | Core | block | DB001, DB002 | mongo operation c.findOne at probe.ts#1 |
| ts-mongo-reexport | Core | block | DB002 | mongo module mongodb at probe.ts#1 |
| ts-redis-read | Core | block | DB001, DB002 | redis operation c.get at probe.ts#1 |
| ts-redis-importtype | Core | block | DB002 | redis module redis at probe.ts#1 |
| ts-deferred | Core | review | DB001U | Unresolved dispatch repo.query at probe.ts#1 |
| ts-cross-layer | Core | block | DB002 | Forbidden layer Infrastructure at probe.ts#1 |
| ts-shell-adapter | Shell | pass | — | — |
| ts-infra-pg | Infrastructure | pass | — | — |
| ts-infra-mongo | Infrastructure | pass | — | — |
| ts-infra-redis | Infrastructure | pass | — | — |
