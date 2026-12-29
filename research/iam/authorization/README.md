# IAM05 → IAM06 → IAM07 · Shared authorization experiment

| Study | Full policy pairs | Deliberately weakened pairs | Evidence |
|---|---:|---:|---|
| [Owner](../poc-iam05/README.md) | 10 | 2 | [IAM05](../poc-iam05/results/outcomes.md) |
| [Tenant](../poc-iam06/README.md) | 11 | 7 | [IAM06](../poc-iam06/results/outcomes.md) |
| [Service](../poc-iam07/README.md) | 8 | 3 | [IAM07](../poc-iam07/results/outcomes.md) |

Each pair uses the same caller and target over Kestrel and a Wolverine 7.4.3 RabbitMQ listener. The expected outcomes are explicit in each study's Cases.cs. Agreement between paths alone cannot pass. The two paths share the [pure decision](Core/Decision.cs) and [database operation](Store.cs). The proof concerns the synthetic order contract only.

## Evidence

- [The issuer fixture](live.py) reuses IAM03's pinned Keycloak 26.8.4 distribution and the DISC03 realm. Five users and five service accounts receive fresh tokens. A disposable loopback client uses direct grants solely to issue test identities. Never enable this fixture on an existing realm. The launcher generates credentials privately and sends tokens to the executable via stdin.
- [The HTTP adapter](Entrypoints.cs) checks the discovered guarded endpoint metadata and uses JWT Bearer. The dispatcher separately validates signatures, lifetime, issuer and audience, then projects subject, tenant, authorized client, permissions and scope. Authentication failures reach the worker as a missing identity. Broker messages carry an opaque ticket, a target and untrusted hints. Tokens never enter the queue.
- Only the dispatcher writes trusted tickets. A worker transaction consumes the ticket, validates its binding, checks the policy and commits the effect together. A mismatched target consumes the ticket without access. The receipt channel carries observations only. A timeout or unexpected destination fails the experiment. The listener and publisher use one test host and a real broker. This setup does not simulate independent host failures.
- The driver takes a snapshot of all eight order versions on both sides of every call. Success requires the exact synthetic marker and zero increments on read or exactly one on the targeted write. Denials must return no payload and change no version. Worker status numbers are application decisions. The 12 weakened runs intentionally violate the expected full policy in a disposable database.
- [Controls](Controls.cs) cover what the matrix cannot. Offline, they refuse tokens signed by a throwaway key with a wrong signature, issuer, audience, lifetime, algorithm or client, and test ambiguous claims and near misses of the read exception. Live, an ownership transfer stays uncommitted while the former owner reads and writes on both paths. All four requests wait and are refused. Eight concurrent uses of one ticket, sent directly to the store, commit one write.
- [The optional YAML](read-exception.example.yaml) resolves test aliases to subjects and permits a narrowly scoped read. All other scenarios run without YAML. Only the explicit example run loads the file. The [live checks](Examples.cs) use fixed calendar dates. No endpoint list is required. The study records `approvedBy` as text and does not verify that person's authority.

## Run in this directory

Use .NET 10.0.405 for replay. The live run also requires Python 3.12, Java 21, curl, disposable PostgreSQL 17 and RabbitMQ 4 services on IPv4 loopback. The [workflow](../../../.github/workflows/iam-isolation.yml) provisions both services on random ports.

```bash
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
```

Replay runs the offline controls, then compares recorded decisions, returned markers and changes with the independent case matrix. It makes no network calls after build. For fresh observations set ACCESS_PG to an Npgsql connection string and ACCESS_AMQP to an AMQP URI. The PostgreSQL role needs permission to create a schema. The RabbitMQ account needs permission to configure, publish and consume the isolated queue. Use only throwaway services. The driver removes its randomly named schema. Discard the broker after the run.

```bash
python3 live.py
python3 live.py --example
```

Both commands verify the 41 saved pairs, the ownership transfers and 11 extra ticket deliveries. The second adds six exception pairs. Use `--archive /absolute/path/to/keycloak.tar.gz` to supply the pinned distribution locally. Use `--write` on a reviewed live run to regenerate all three reports. Only the baseline matrix is persisted. No generated principal IDs, bearer tokens, ticket IDs or credentials belong in the reports.
