# POC-DB01 · Database access and dependency rules

[Results](results/outcomes.md) · [Evidence](results/evidence.json) · [Policy](architecture.yaml) · [Cases](cases.yaml)

**สรุป** กำหนดให้ Infrastructure ใช้ไดรเวอร์ฐานข้อมูลได้ ส่วน Shell เรียกผ่าน adapter และ Core รับข้อมูลที่โหลดมาแล้ว ตัวตรวจแยกการเรียกฐานข้อมูล การอ้างถึงชนิดของไดรเวอร์ และการนำ entity ที่ผูกกับตารางเข้ามาใน Core ออกจากกัน ถ้ามองเห็นเพียง interface หรือ delegate จะส่งให้ตรวจต่อ

## Boundary

The shared [YAML policy](architecture.yaml) permits Infrastructure to use the configured database providers. Shell can call an adapter and pass materialized values to Core. Core may return an immutable decision or data describing the desired work. Reading from storage is also an external dependency. This supersedes no earlier gate.

| Rule | Decision | Evidence |
|---|---|---|
| DB001 | Block | A driver operation outside Infrastructure, including constructors and selected property accesses |
| DB002 | Block | A provider type, TypeScript import or forbidden dependency between layers |
| DB003 | Block | C# persistence attributes in Core or a referenced entity carrying a configured mapping attribute |
| DB001U | Review | Unresolved Core dispatch through a port, delegate or deferred query. This is a risk signal, not evidence that a database operation occurred |

The same source can trigger several rules. One block takes priority over reviews. Returning a SQL string is a data-only control. It makes no claim about SQL validity or safe use. Prefer a domain request such as LoadOrder over embedding SQL in Core.

## What was tested

- [Roslyn](Program.cs) compiles 32 isolated C# probes with assembly identities Shop.Core, Shop.Shell and Shop.Infrastructure. Real reference assemblies come from System.Data.Common, EF Core, Npgsql, MongoDB.Driver, MongoDB.Bson and StackExchange.Redis. The driver types are deliberately resolvable even for prohibited layers. The experiment inspects symbol use and mapping metadata in all submitted source, including private helpers. It does not infer that every method will execute.
- The [TypeScript inspector](inspect.mjs) checks 16 probes against the exact Node declarations from [POC-08](../../fcis/poc-08/package.json). It uses TypeScript module resolution for type-only imports, re-exports and aliases, and resolved signatures for calls. The sample Infrastructure module is a stand-in for an allowed adapter. The type checks and the no-emit compiler never execute application code.
- The [runner](run.py) withholds expectations from both engines and checks rule IDs and source locations. Four unresolved cases, including an injected repository and an IQueryable, remain review. Across both languages, 28 probes blocked, 4 required review and 16 passed.
- Five pairs use the same method or TypeScript source in different layers. A second run prohibits driver use in Infrastructure without changing any probe source. Exactly eight adapter cases change from pass to block. All findings for the other 40 remain identical. Source hashes and the two sets of findings are retained. Missing layer inventory, duplicate YAML keys and ambiguous provider mappings fail the checks.

## Reproduce

Use the full checkout on Linux with .NET SDK 11.0.101, Python 3.12, Node 24 and npm 11. The two dependency lockfiles are committed. No database server or credentials are required.

```bash
cd research/database/poc-db01
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
npm --prefix ../../fcis/poc-08 ci --ignore-scripts
python3 run.py --check
```

The suite restores NuGet in locked mode, builds the inspector, checks both policies and compares both reports byte for byte. Run `python3 run.py` to regenerate them. A fresh directory under `.work/` holds the exact generated inputs and diagnostics.

To check a self-contained C# or TypeScript probe under a selected layer, use the following example.

```bash
mkdir -p .work
echo 'export function read(p:{get():number}){return p.get()}' > .work/example.ts
python3 run.py --scan .work/example.ts --layer Core
```

This example returns 3 for review. The other exits are 0 pass, 1 block and 2 check-failed. A missing dependency or unrecognized layer must fail instead of silently allowing a probe. The selected layer determines how the probe is analyzed. Use trusted source only.

## Limits and next experiments

Single-file probes and synthetic project identities are used here. The CLI does not discover a real application's project graph or police unused package declarations. It cannot prove absence of dynamic access, hidden adapters, reflection, deferred execution or unmapped entities. A policy can flag harmless uses of provider-owned APIs. Provider coverage is limited to the configured assemblies and packages. No SQL, live CRUD, permissions, data migration or transaction behavior was tested.

The [database roadmap](../../../ROADMAP.md#database-track) separates relational migration compatibility, document validation, cache ownership, service access rights and transaction consistency into POC-DB02 through POC-DB06.
