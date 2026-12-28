# CH-Architecture

**CH-Architecture** คือเครื่องมือสำหรับตรวจสอบและบังคับใช้กฎของ Software Architecture โดยอัตโนมัติ ช่วยให้ทีมตรวจพบการละเมิดขอบเขตของสถาปัตยกรรมตั้งแต่ระหว่างพัฒนาไปจนถึง CI/CD

รุ่น Preview ใช้ `ch-arch` ตรวจทิศทาง dependency ทั้ง solution หรือตรวจ purity ของ Core ทีละโปรเจกต์ได้ เมื่อพบโค้ดที่อ่านนาฬิกา แก้ข้อมูลที่รับเข้ามา หรือเรียก callback ที่ยังวิเคราะห์ไม่ได้ รายงานจะระบุไฟล์ บรรทัด และเหตุผลให้ทีมแก้โค้ดหรือส่งให้คนรีวิว

[เริ่มใช้กับ C# ทีละขั้น](docs/getting-started.th.md) · [ตั้งค่า IntelliSense](docs/getting-started.th.md#editor) · [สร้างแพ็กเกจและตั้งค่า CI (English)](docs/product.md) · [ทดลองตรวจสามเลเยอร์](#try-the-gate) · [แผนงาน](#roadmap)

## ปัญหาที่แก้

สมมติร้านให้ส่งฟรีทุกวันที่ 1 ตามเวลา UTC ถ้า `IsFree()` อ่าน `DateTime.UtcNow` เอง เทสต์เดียวกันอาจผ่านวันนี้และพรุ่งนี้กลับล้มเหลว คนรีวิวต้องตามหาว่ากฎนี้อ่านเวลาจากไหน แม้โค้ดจะคอมไพล์ได้ตามปกติก่อนติดตั้งตัวตรวจ

แนวทาง **Functional Core, Imperative Shell (FCIS)** แยกหน้าที่ให้ทดสอบได้ตรงจุด

```csharp
// Core ก่อนแก้ — ch-arch รายงาน FC012 ที่การอ่านนาฬิกา
public static bool IsFree() => System.DateTime.UtcNow.Day == 1;

// Core หลังแก้ — ลองส่ง 1 กับ 2 เพื่อทดสอบได้ทุกวัน
public static bool IsFree(int utcDay) => utcDay == 1;
```

**Shell** อ่านเวลาแล้วเรียก `Shipping.IsFree(System.DateTime.UtcNow.Day)` ส่วน **Core** ตัดสินจากค่าที่รับมา

### เมื่อรับคำสั่งซื้อ ใครตัดสินใจ ใครบันทึกผล

ใน [ตัวอย่างสามเลเยอร์](poc-04/README.md) [Shell](poc-04/Demo/Shell/Program.cs) ส่งคำสั่งซื้อให้ [Core](poc-04/Demo/Core/Orders.cs) ตัดสินจากยอดเงินหน่วยเซนต์ แล้วนำผลที่ได้ไปบันทึกใน [Outbox](poc-04/Demo/Infrastructure/Outbox.cs) ที่เก็บข้อมูลในหน่วยความจำ

```mermaid
sequenceDiagram
    participant S as Shell
    participant C as Core
    participant I as Infrastructure
    S->>C: Orders.Decide(order)
    alt ยอดไม่เกิน 0
        C-->>S: RejectOrder
    else ยอด 1–100,000
        C-->>S: SaveOrder
    else ยอดเกิน 100,000
        C-->>S: RequestReview
    end
    S->>I: Outbox.Send(id, message)
    I-->>S: คืนข้อความที่บันทึกไว้
```

เช่น ยอด 100,001 เซนต์ทำให้ Core คืน `RequestReview` จากนั้น Shell ส่งข้อความ `review` ไปยัง Outbox ทีมจึงทดสอบเกณฑ์ยอดเงินได้โดยไม่ต้องสร้าง Outbox

## เลือกวิธีใช้

| สิ่งที่อยากตรวจ | เริ่มที่ไหน | ขอบเขต |
|---|---|---|
| Core มีการอ่านเวลาหรือเปลี่ยนสถานะที่ไม่ควรเกิดขึ้นหรือไม่ | [คู่มือ CLI พร้อมตัวอย่างที่ลองได้](docs/getting-started.th.md) | แพ็กเกจ preview สำหรับ Core ทีละหนึ่ง `.csproj` ใช้ .NET SDK 10 หรือ 11 |
| โปรเจกต์ใดอ้างถึงกันได้ มี dependency วนเป็นวงจรหรือไม่ | [ตรวจ solution](docs/getting-started.th.md#solution) | ตรวจ `ProjectReference` โดยตรงของทุก C# project ใน `.sln` หรือ `.slnx` |
| Core อ้างถึง Infrastructure ผิดทิศทาง หรือ Shell จัดการผลลัพธ์ไม่ครบหรือไม่ | [POC-04](#try-the-gate) | ตรวจตัวอย่างสามเลเยอร์ด้วย Python และ .NET 11 ใน repo นี้ |
| การเปลี่ยน API ทำให้ client เดิมพังหรือไม่ | [REST](poc-09/README.md) · [gRPC](poc-10/README.md) · [SSE / WebSocket](poc-11/README.md) | ทดลองกับสัญญาและข้อมูลตัวอย่างของแต่ละ POC |
| ต้องการตรวจหลายส่วนพร้อมกัน | [POC-13](poc-13/README.md) | รวมผลจากตัวตรวจ 7 ด้านบนชุดตัวอย่างที่กำหนด |

หลัง [ติดตั้ง CLI และเพิ่ม NuGet source](docs/getting-started.th.md#install) ให้รันจาก root ของแอปที่เชื่อถือได้ เปลี่ยน path เป็นโปรเจกต์ Core ของทีม

```bash
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
ch-arch validate
ch-arch check
```

`init` สร้าง `architecture.yaml` และเพิ่มหรือใช้ analyzer ที่เข้ากันได้ ใช้ `validate` ตรวจ YAML และ path โดยไม่ build ส่วน `check` ตรวจ Release build ของโปรเจกต์ที่เลือก ใช้ exit code เพื่อตัดสินผลใน CI

### จากโค้ดใน Core สู่ผลตรวจใน CI

```mermaid
flowchart LR
    Core["โค้ด C# ใน Core"] --> Build["Release build"]
    Policy["architecture.yaml"] -->|เลือกโปรเจกต์| Build
    Build -->|ผลจาก Roslyn| Gate["ch-arch check"]
    Policy -->|กำหนดนโยบาย| Gate
    Gate --> Report["รายงานผลและตำแหน่ง"]
    Gate --> Exit["Exit code สำหรับ CI"]
```

ตัวอย่างเช่น หาก Core อ่าน `UtcNow` ตัวตรวจจะชี้ตำแหน่งด้วยรหัส `FC012` และคืน exit code 1 แต่ถ้าโหลด analyzer ไม่สำเร็จ จะได้ exit code 2 เพราะยังตรวจไม่ครบ [ดูวิธีแยกผลทั้งสี่แบบ](docs/getting-started.th.md#results)

| Exit | ผล | ขั้นต่อไป |
|---:|---|---|
| 0 | `pass` | กฎที่ตรวจผ่านแล้ว รันเทสต์พฤติกรรมธุรกิจต่อ |
| 1 | `block` | ดูตำแหน่งที่รายงาน แก้การละเมิดกฎแล้วตรวจซ้ำ |
| 2 | `check-failed` | ตรวจ YAML, restore, build และการโหลด analyzer เพราะยังสรุปผลไม่ได้ |
| 3 | `review` | ให้คนตรวจจุดที่ยังสรุปไม่ได้ เช่น callback ที่ผู้เรียกส่งเข้ามา |

**ขอบเขตของ preview** คำสั่ง `ch-arch check` ตรวจ purity และเลือกตรวจ [ProjectReference ของ Core](docs/getting-started.th.md#dependencies) ได้ในรอบเดียว ใช้ [profile solution](docs/getting-started.th.md#solution) เพื่อตรวจทิศทาง reference และวงจร ส่วนการตรวจการใช้ type ข้ามเลเยอร์และสัญญา API ใช้คำสั่งของแต่ละ POC แยกกัน แม้ไฟล์ตั้งค่าจะชื่อ `architecture.yaml` เหมือนกัน โครงสร้างของไฟล์ก็ต่างกัน

## Experiments

| Experiment | Question | SDK | Evidence |
|---|---|---|---|
| [POC-01 · Purity](poc-01/README.md) | Which operations do three Roslyn analyzers flag? | 10.0.100 | [72-case comparison](poc-01/results/matrix.csv) |
| [POC-02 · Dependencies](poc-02/README.md) | What changes when the model and implementation disagree? | 10.0.100 | [17 fixtures across four tools](poc-02/results/outcomes.md) |
| [POC-03 · C# 15 unions](poc-03/README.md) | Can the compiler and analyzers prevent missing cases and executable payloads? | 11.0.101 | [47 cases](poc-03/results/outcomes.md) |
| [POC-04 · Unified policy](poc-04/README.md) | Can a single specification catch violations and missing checks? | 11.0.101 | [32 scenarios](poc-04/results/outcomes.md) |
| [POC-05 · Interprocedural purity](poc-05/README.md) | Which Core entry points reach a prohibited operation across assemblies? | 11.0.101 | [33 entry points and 72 replay cases](poc-05/results/outcomes.md) |
| [POC-06 · Alias and escape analysis](poc-06/README.md) | Can the same helper mutate a fresh object and a borrowed one safely? | 11.0.101 | [48 probes](poc-06/results/outcomes.md) |
| [POC-07 · Frontend architecture](poc-07/README.md) | Which TypeScript dependencies do four tools detect under one policy? | Node 24 | [32 importers](poc-07/results/outcomes.md) |
| [POC-08 · Frontend purity](poc-08/README.md) | Can we trace hidden effects through helpers and distinguish database calls from data? | Node 24 | [65 probes](poc-08/results/outcomes.md) |
| [POC-09 · REST contracts](poc-09/README.md) | Which OpenAPI changes break existing clients and examples? | Node 24 | [30 scenarios](poc-09/results/outcomes.md) |
| [POC-10 · gRPC contracts](poc-10/README.md) | Which Protobuf changes break generated clients and streaming modes? | Node 24 | [29 scenarios](poc-10/results/outcomes.md) |
| [POC-SQ01 · Native comparison](poc-sq01/README.md) | Which findings overlap with SonarQube Community Build? | 11.0.101 + Node 24 | [Comparison](poc-sq01/results/outcomes.md) |
| [POC-11 · SSE and WebSocket](poc-11/README.md) | Do observed messages conform to channel, direction and schema? | Node 24 | [39 scenarios](poc-11/results/outcomes.md) |
| [POC-SQ02 · External issues](poc-sq02/README.md) | Do imported findings retain their locations and call paths? | 11.0.101 + Python 3.12 | [Three layouts](poc-sq02/results/outcomes.md) |
| [POC-13 · Unified gate](poc-13/README.md) | Can seven checks share one gate and evidence format? | 11.0.101 + Node 24 | [26 scenarios](poc-13/results/evidence.json) |
| [POC-SQ03 · Quality Gate and CI](poc-sq03/README.md) | Can the server gate enforce CH review and failure outcomes? | 11.0.101 | [Six analyses](poc-sq03/results/main.json) |
| [POC-DB01 · Database access](poc-db01/README.md) | Can Core and Shell avoid direct database dependencies? | 11.0.101 + Node 24 | [48 probes](poc-db01/results/outcomes.md) |
| [POC-MQ01 · Messaging boundaries](poc-mq01/README.md) | Can the gate separate broker SDK access from event data and adapter calls? | 11.0.101 + Node 24 | [147 probes](poc-mq01/results/outcomes.md) |
| [POC-MQ02 · Message contracts](poc-mq02/README.md) | Which message changes fail during a rolling deployment even when both same-version pairs pass? | Node 24 | [53 scenarios](poc-mq02/results/outcomes.md) |
| [POC-MQ03 · Outbox and inbox](poc-mq03/README.md) | Which transaction boundaries protect orders and inventory when a worker dies? | Python 3.12 + PostgreSQL 17 + RabbitMQ 4 | [23 scenarios](poc-mq03/results/outcomes.md) |
| [POC-MQ04 · Consumer idempotency](poc-mq04/README.md) | When can a Wolverine consumer repeat a reservation despite deduplication? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 | [20 scenarios](poc-mq04/results/outcomes.md) |
| [POC-MQ05 · Retries and dead letters](poc-mq05/README.md) | Does a broker ACK mean the reservation was committed, and where does a failed message go? | .NET 10.0.405 + PostgreSQL 17 + RabbitMQ 4 Management | [20 scenarios](poc-mq05/results/outcomes.md) |
| [POC-MQ06 · Event ownership](poc-mq06/README.md) | Which publishers, bindings and actual receivers violate the event contract? | .NET 10.0.405 + RabbitMQ 4 Management | [23 scenarios](poc-mq06/results/outcomes.md) |

Use the toolchain specified in each experiment. Enter the relevant directory before running commands. Keep the full checkout because POC-04 and POC-05 reuse the POC-03 analyzer, and POC-05 also reads fixtures from POC-01 and POC-04. POC-01 preserves the historical analyzer snapshot and measurements. Its three candidates all fell short of its strict benchmark thresholds.

## Try the gate

ทดลองตรวจระบบรับคำสั่งซื้อสามเลเยอร์จาก root ของ CH-Architecture บน Linux ที่มี Python 3.12 และ .NET SDK 11.0.101 ใช้ repo ฉบับเต็มที่เชื่อถือได้ เพราะ MSBuild รันคำสั่งของโปรเจกต์ได้ ตัวอย่างนี้มี [policy ของตัวเอง](poc-04/architecture.yaml) และรันได้โดยไม่ต้องติดตั้ง CLI

```bash
cd poc-04
python3 -m venv .venv
source .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 gate.py --json
```

ตัวอย่างเดิมควรได้ `"status": "pass"` และ `diagnostics` เป็นรายการว่าง ลองเทียบ `projectReferences` กับ `observedUses` เพื่อดูความต่างระหว่างสิ่งที่โปรเจกต์อ้างถึงกับสิ่งที่โค้ดใช้จริง ใน [กรณี forbidden-unused](poc-04/results/outcomes.md) Core อ้างถึง Infrastructure โดยไม่ได้เรียกใช้เลย จึง build ผ่าน แต่ตัวตรวจรายงาน AR004 ให้ลบ reference ที่ผิดกฎออก

The coordinator distinguishes pass (0), block (1), incomplete check (2) and human review (3). Read the [policy](poc-04/architecture.yaml) and [scope limits](poc-04/README.md#limits) before using the results. A clean scan cannot prove that every path is pure.

## Roadmap

[Product Development](#product-development) · [R&D](#research)

Product Development turns verified checks into supported tooling. R&D continues in parallel. Each capability moves into the product with a documented scope, regression cases and a test against the packaged consumer experience. An experiment's results describe its fixtures, not release readiness.

### Product Development

Check a C# solution graph or one Core project. [Product sources](src/product/) · [Build, test and release](docs/product.md) · [User guide](docs/getting-started.th.md)

| ID | Priority | Deliverable | Status |
|---|---|---|---|
| DEV-01 | Critical | Separate the pure policy Core, CLI shell and analyzer packaging. Build without POC sources. | Implemented for FCIS |
| DEV-02 | Critical | Version and verify a matched NuGet tool and analyzer. Test clean installs on .NET 10 and 11 before publishing. | Pipeline implemented, first publication pending |
| DEV-03 | Critical | Provide one CLI for policy selection, consistent diagnostics and exit codes across rule families. | [Purity and project references](docs/product.md#policy-selection) for one Core |
| DEV-04 | Critical | Publish an `architecture.yaml` schema with validation and editor IntelliSense. | [Schema v1](src/product/schemas/architecture.v1.schema.json), [VS Code and CLI validation](docs/product.md#editor-and-validation) |
| DEV-05 | Critical | Check multiple projects in a solution and enforce dependency direction across them. | [Direct references and cycles](docs/product.md#solution-dependencies) in .sln and .slnx |
| DEV-06 | Critical | Create and update a baseline of existing findings with stable identities. | Planned |
| DEV-07 | High | Compare PR findings against the base revision and gate new violations. | Planned |
| DEV-08 | High | Ship reusable consumer workflows for GitHub Actions and Azure DevOps. | Planned |
| DEV-09 | High | Generate a navigable HTML report from the same results as JSON and SARIF. | Planned |
| DEV-10 | High | Require a reason and expiry for policy exceptions and flag expired entries. | Planned |
| DEV-11 | Medium | Surface diagnostics and configuration help in IDEs, starting with VS Code. | Planned |
| DEV-12 | Medium | Aggregate versioned results across repositories in a team dashboard. | Planned |

| Target | Scope |
|---|---|
| v0.1.0 | Product layout, NuGet packages, a single-project FCIS CLI with direct reference checks and the policy schema |
| v0.2.0 | Solution checks and dependency rules across projects |
| v0.3.0 | Baselines, PR gate and consumer CI templates |
| v0.4.0 | HTML reports and time-limited exceptions |
| v0.5.0 | Plugin SDK and agent integration after research validation |
| v1.0.0 | Stable API, policy compatibility and production support criteria |

<a id="research"></a>
### R&D

**Self-check** · [POC-CORE06](poc-core06/README.md) checks the framework’s project boundaries and runs the packaged CLI against its three Core projects. The [CORE05 preview](poc-core05/README.md) packages the Core purity check for other repositories. [POC-AI01](poc-ai01/README.md) and [POC-AI02](poc-ai02/README.md) are complete. POC-12 remains deferred. The existing POC-04 gate remains available independently.

| Stage | Experiment | Research question |
|---|---|---|
| POC-12 | GraphQL contracts · Deferred (low) | Which schema changes invalidate actual queries, mutations or subscriptions? |
| POC-14 | Real-world validation · High | Measure detection rates, false positives, coverage gaps and [installation effort](#five-minute-installation-goal) in existing applications. |
| [POC-14A](https://github.com/codehardth/CH-Architecture/pull/30) | Generated code and object initialization · Complete | Summarize generator output, retain counts for accepted generators, distinguish construction from mutation and verify physical source identity under `#line`. |
| [POC-14B](poc-14b/README.md) | Entity mutation and purity profiles · Fixture verified | [24 cases](poc-14b/results/evidence.json) produced 25 findings in each profile. Pragmatic moved four to review and keeps ordinary builds working. Strict remains the default. |
| [POC-14C](poc-14c/README.md) | Large reports · Fixture verified | [13 cases](poc-14c/results/evidence.json) keep the decision and counts past the old 1 MiB limit. Reports over 16 MiB become a summary per file and rule. Incomplete results never pass. |
| [POC-14D](poc-14d/README.md) | Central package management and .NET 10 SDK · Verified | [20 cases](poc-14d/results/evidence.json) cover installation, restore and analyzer version checks on a runner with only .NET 10. |
| POC-15 | AI agent integration | Can Claude Code and Codex use the same policy and diagnostic paths during edits and review? |

[The first domain trial](https://github.com/codehardth/CH-Architecture/pull/30) reported 956 hand-written findings after separating generator output and initialization. The author identified 737 as entity state changes. These counts are a starting point for POC-14B. Establish ground truth before claiming a false-positive rate. The trial used a copy with central package management removed.

#### Framework implementation

CORE01 selected C# .NET 11 for CORE02–03 and retained Python for experiments. CORE06 checks the Release project graph and both the source and packaged analyzers.

| Stage | Experiment | Evidence needed |
|---|---|---|
| [POC-CORE01](poc-core01/README.md) | Python vs C# .NET 11 | [16,492 cases](poc-core01/results/correctness.json), [benchmarks](poc-core01/results/benchmark.json), deployment, maintainability, CH.Purity self-check and [ADR](poc-core01/ADR-CORE01-001.md) |
| [POC-CORE02](poc-core02/README.md) | Strongly typed architecture specification | [96 checks](poc-core02/results/evidence.json) across the POC-04 and POC-13 YAML profiles, with typed C# models and source diagnostics |
| [POC-CORE03](poc-core03/README.md) | Functional policy engine | [C# union decisions](poc-core03/results/evidence.json) across 16,492 gate cases, 32 FCIS replays, 512 graphs and 25 additional probes |
| [POC-CORE04](poc-core04/README.md) | Analyzer plugin protocol | [48 probes and two live scans](poc-core04/results/evidence.json) with a .NET 11 host, Python and Node.js adapters, coverage checks and failure handling |
| [POC-CORE05](poc-core05/README.md) | CH.Architecture CLI and distribution | [Installation evidence](poc-core05/results/evidence.json) for a .NET tool, NuGet analyzer, repeatable init, text, JSON and SARIF output |
| CORE05 adoption check | [Install in a different repository in five minutes](#five-minute-installation-goal) | Timed clean checkout, real diagnostic, successful repair and reproducible CI setup |
| [POC-CORE06](poc-core06/README.md) | Self-hosting | [12 projects and 23 deliberate violations](poc-core06/results/evidence.json) covering boundaries, source and package builds, analyzer removal and suppressed findings |

#### Five-minute installation goal

After CORE05, a developer should be able to install CH.Architecture and verify enforcement in an existing, independent repository in **five minutes or less**. The [automated trial](poc-core05/results/evidence.json) exercises a separate fixture repository with a local package feed. Adoption time in an existing application with manual edits remains a POC-14 measurement.

1. Begin with a clean checkout of a working application, its supported SDK and access to the package feed. No CH packages are cached or installed. No framework checkout, POC scripts or manual source copying are needed.
2. Start timing at the first installation command. Install the .NET tool, run `ch-arch init --template fcis` to add the NuGet analyzer and an editable policy, then run `ch-arch check`. Preserve existing project configuration and verify a second init is safe.
3. Confirm a clean baseline, introduce a temporary clock read in Core, verify FC012 with a source location and a nonzero exit, then remove it. Stop the timer on a clean rerun. Include downloads, restore, build and any manual edits.
4. Record elapsed time, exact commands, environment and any failures for each trial. Repeat on a fresh machine or runner and publish the results with POC-14. Report cold and warm timings separately.

Verify the same policy in CI with machine-readable JSON and SARIF. POC-15 will test changed-file feedback and guidance for Claude Code and Codex while preserving the full CI gate.

#### AI coding and architecture governance

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| [POC-AI01](poc-ai01/README.md) | Architecture specification integrity | Critical | Can CI distinguish implementation fixes from policy edits, suppression and deleted checks, using a trusted baseline? |
| [POC-AI02](poc-ai02/README.md) | Cross-layer semantic consistency | Critical | Do database, domain, API and UI preserve units, precision, nullability and ownership of decisions? |
| POC-AI03 | AI-generated code adversarial testing | High | Which plausible generated changes pass unit tests yet violate architecture? |
| POC-AI04 | Architecture drift detection | High | Can we trace changes in dependencies and accepted risks over successive revisions? |
| POC-AI05 | Agent feedback and automated repair | High | Can agents repair findings and verify the result without weakening the policy? |

#### Database track

[POC-08](poc-08/database.md) established the driver-call baseline. A read can depend on mutable state just as a write can change it. Access rules, schema compatibility and operational guarantees need different evidence.

| Stage | Experiment | Research question |
|---|---|---|
| POC-DB02 | RDBMS schema and migration compatibility | Can PostgreSQL and other relational migrations preserve constraints and support old and new readers and writers? |
| POC-DB03 | NoSQL document and schema validation | Do MongoDB collection validators, stored documents and writers agree across versions? |
| POC-DB04 | Cache, Redis and key ownership | Do key prefixes, ACLs, encodings and expiry policies match the owning service? |
| POC-DB05 | Cross-bounded-context data ownership | Do effective roles and query paths preserve declared ownership of tables and collections? |
| POC-DB06 | Transaction boundaries and data consistency | Which guarantees survive failures, retries and concurrent updates across stores? |

#### Messaging track

Use Wolverine as the primary .NET messaging framework from MQ04 onward. Keep delivery and business invariants independent of the transport and compare the observed configuration with [Discovery](#architecture-discovery-track).

Keep broker access in Infrastructure. Core returns decisions and event data. Shell coordinates adapters. Use compiler evidence for dependency checks, contract comparisons for compatibility and failure tests for delivery guarantees.

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| [POC-MQ01](poc-mq01/README.md) | Messaging dependencies and FCIS boundaries | Critical | Can C# and TypeScript distinguish direct SDK use, forbidden dependencies and unresolved dispatch from data-only events? |
| [POC-MQ02](poc-mq02/README.md) | Message contracts and schema compatibility | Critical | [53 scenarios](poc-mq02/results/outcomes.md) extend [POC-11](poc-11/README.md). Cross-version checks caught 24 incompatibilities missed by checking the baseline and target pairs alone. |
| [POC-MQ03](poc-mq03/README.md) | Transactional outbox and inbox | Critical | [23 scenarios](poc-mq03/results/outcomes.md) exercised local commits, publisher confirms and consumer acknowledgements. All six broken controls were detected. POC-DB06 covers the broader transaction study. |
| [POC-MQ04](poc-mq04/README.md) | Consumer idempotency and deduplication | Critical | [20 scenarios](poc-mq04/results/outcomes.md) detected six broken controls. A receipt committed with the reservation prevented duplicate effects under concurrent delivery and a retry after commit. Wolverine's own SQL transaction also prevented duplicates but did not detect changed units. |
| [POC-MQ05](poc-mq05/README.md) | Retries, acknowledgements and dead letters | High | [20 scenarios](poc-mq05/results/outcomes.md) distinguish handler retries from RabbitMQ redelivery. The durable listener acknowledged before the effect with a stored inbox row. The dead-letter setting, not the listener mode, decided where failures went. Seven broken controls were detected. |
| [POC-MQ06](poc-mq06/README.md) | Event ownership and service topology | High | [23 scenarios](poc-mq06/results/outcomes.md) found an extra receiver even when all bindings were approved. Matching patterns against declared keys found the same leak without traffic. The policy blocked 13 scenarios and flagged unobserved events and cycles for review. |
| POC-MQ07 | Ordering and concurrency | High | Which per-key ordering guarantees survive parallel workers, retries and rebalancing? |
| POC-MQ08 | Sagas and distributed transactions | High | Do timeouts, late replies and compensations preserve business invariants? |
| POC-MQ09 | Event-driven architecture drift | High | Which changes to code, routing and permissions introduce undeclared message flows? |
| POC-MQ10 | Failure injection and recovery | High | What happens to pending, duplicated and in-flight messages during crashes, outages and replay? |

#### Identity and access management track

Use Keycloak as the first identity provider. Express required access as conventions and reviewed exceptions. Compare those requirements with [discovered evidence](#architecture-discovery-track) from the application and the provider. Keep provider-specific extraction in adapters. Use runtime tests where static evidence cannot establish enforcement.

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| POC-IAM01 | Authentication boundary and JWT validation | Critical | Which entry points enforce the expected scheme, signature, issuer, audience and lifetime checks? |
| POC-IAM02 | Endpoint authorization coverage | Critical | Does each route enforce the required policy after group, fallback and anonymous-access rules are applied? |
| POC-IAM03 | Keycloak configuration and role mapping | Critical | Do realm roles, client roles, composites and claim mappers grant the intended application permissions? |
| POC-IAM04 | Cross-layer permission consistency | Critical | Can a caller reach the same use case through an API or a message handler with weaker authorization? |
| POC-IAM05 | Resource ownership and authorization | Critical | Can a user with the right action permission access another owner's resource? |
| POC-IAM06 | Multi-tenant isolation | Critical | Can a conflicting tenant in a route, token or message cross the storage boundary? |
| POC-IAM07 | Service-to-service authorization | High | Are service accounts limited to the intended audiences, scopes and operations? |
| POC-IAM08 | OAuth 2.0 and OIDC client configuration | High | Do grants, redirect URIs, PKCE and client authentication match each client type? |
| POC-IAM09 | Privilege escalation and permission drift detection | High | Which changes to roles, groups or mappers expand effective access without approval? |
| POC-IAM10 | Runtime policy validation with Keycloak | High | Do real tokens from an isolated realm produce the expected allow, challenge and forbid outcomes? |
| POC-IAM11 | Fine-grained authorization and ABAC | High | Do subject, resource and environment attributes enforce the expected decisions, including missing attributes? |
| POC-IAM12 | Identity provider abstraction | Medium | Can a second provider supply equivalent evidence while keeping unsupported capabilities visible? |

#### Architecture discovery track

Collect observed facts separately from the rules that define expected behavior. Start with ASP.NET Core, Keycloak, RabbitMQ and Wolverine. Derive defaults from conventions so teams maintain exceptions without listing every endpoint in YAML. Record provenance and surface unresolved or missing evidence for review.

| Stage | Experiment | Priority | Research question |
|---|---|---|---|
| POC-DISC01 | Unified architecture discovery model | Critical | Can a common model represent endpoints, identities, handlers, resources and relationships with source locations and confidence? |
| POC-DISC02 | ASP.NET Core endpoint discovery | Critical | Can controller and minimal API metadata reveal routes, inherited policies, fallback rules and anonymous overrides? |
| POC-DISC03 | Keycloak configuration discovery | Critical | Can a redacted realm export or read-only adapter recover clients, roles, scopes and mappings without storing secrets? |
| POC-DISC04 | RabbitMQ topology discovery | Critical | Can exchanges, queues, bindings and dead-letter routes be reconciled with deployed topology? |
| POC-DISC05 | Wolverine and MassTransit discovery | High | Which publishers, handlers, routes and durability settings can Wolverine expose? Can a legacy MassTransit adapter supply the same facts? |
| POC-DISC06 | Convention and exception resolution | Critical | Can defaults plus scoped exceptions with owners and expiry dates resolve requirements and flag ambiguity? |
| POC-DISC07 | Cross-source architecture matching | Critical | Can we match required permissions to routes and roles, and message contracts to handlers and queues, without silently dropping unmatched facts? |
| POC-DISC08 | Architecture snapshot and drift detection | High | Can CI distinguish material changes from unstable identifiers and incomplete snapshots? |
| POC-DISC09 | OPA vs CH policy engine benchmark | Medium | How do identical facts and policies compare on correctness, explainability, execution cost and maintenance? |

#### SonarQube Community Build track

Keep CH verdicts available locally and on pull requests. Compare native detection first. Importing CH findings into the baseline would hide gaps and double-count detections. Use a separate project for the combined run.

| Stage | Experiment | Research question |
|---|---|---|
| POC-SQ04 | Combined analysis | What extra coverage remains after matching native and imported findings by cause and location? Retain both sources for audit. |

[License](LICENSE)
